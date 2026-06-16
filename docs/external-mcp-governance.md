# Governing External (Third-Party) MCP Servers

This guide explains how to put MCP servers you **do not deploy yourself** — for example a
Dynamics 365 (D365) MCP endpoint or `https://mcp.envoy.com/mcp` — behind the gateway, and how
to govern CRUD usage by controlling and rate-limiting destructive tools.

There are two ways to front an MCP server you don't run:

| Approach | When to use | Deploys a pod? |
| --- | --- | --- |
| **External adapter** (native, bare URL) | The server already speaks **streamable HTTP** and is reachable from the gateway. | No |
| **`mcp-proxy` adapter** | The server is **stdio-only** (e.g. an `npx`/`uvx` package) or needs custom credential bootstrapping. | Yes (a thin proxy) |

The `mcp-proxy` pattern is documented in [`sample-servers/mcp-proxy`](../sample-servers/mcp-proxy/README.md).
The rest of this document focuses on the native **external adapter** path and the governance controls.

---

## 1. Registering an external adapter (bare URL)

Set `externalUrl` instead of `imageName`/`imageVersion`. The gateway stores the adapter and proxies
`/adapters/{name}/mcp` straight to the external endpoint — **no Kubernetes deployment is created**.

```http
POST /adapters
Content-Type: application/json

{
  "name": "d365",
  "externalUrl": "https://contoso.crm.dynamics.com/mcp",
  "description": "Dynamics 365 MCP server (hosted by Microsoft)",
  "requiredRoles": ["crm.user"]
}
```

`externalUrl` must be an absolute `http(s)` URL and is **mutually exclusive** with
`imageName`/`imageVersion`. The hosting mode is fixed at creation time and cannot be changed on update.

`GET /adapters/d365/status` returns a synthetic `{"replicaStatus":"External", ...}` and the logs
endpoint reports that logs are not available, since there is no pod to inspect.

### Authenticating to the external server

Most third-party servers require credentials. Supply outbound headers with `externalHeaders`; they are
injected on every request to the external server. To protect the upstream, the gateway **does not**
forward its internal identity headers (`X-Mcp-*`) or the gateway shared secret to external adapters.

```json
{
  "name": "envoy",
  "externalUrl": "https://mcp.envoy.com/mcp",
  "externalHeaders": {
    "Authorization": "Bearer ${ENVOY_TOKEN}",
    "x-api-key": "${ENVOY_API_KEY}"
  },
  "description": "Envoy MCP server"
}
```

> Treat `externalHeaders` as secret material — it is stored with the adapter record (Cosmos DB in
> production). For short-lived/rotating tokens, prefer the `mcp-proxy` + workload-identity pattern.

---

## 2. Governing CRUD: controlling destructive tools

Who may *reach* an adapter is controlled by `requiredRoles` + ownership + the `mcp.admin` role
(see [`docs/entra-app-roles.md`](entra-app-roles.md)). To go further and control *which tools* a
caller may invoke, attach a per-adapter `toolAccess` policy. When enabled, the gateway parses each
inbound JSON-RPC `tools/call` and enforces the policy **before** forwarding upstream.

```json
{
  "name": "d365",
  "externalUrl": "https://contoso.crm.dynamics.com/mcp",
  "requiredRoles": ["crm.user"],
  "toolAccess": {
    "enabled": true,
    "blockedTools": ["purge_audit_log"],
    "destructiveTools": ["create_record", "update_record", "delete_record"],
    "allowedRolesForDestructiveTools": ["crm.writer"]
  }
}
```

Enforcement rules (case-insensitive tool names):

- **`blockedTools`** — no caller may invoke these; the request is rejected with `403`.
- **`destructiveTools`** — invoking one requires the caller to be the adapter **creator**, hold the
  **`mcp.admin`** role, or hold one of **`allowedRolesForDestructiveTools`**. Otherwise `403`.
- Read/metadata methods (`initialize`, `tools/list`, `ping`, notifications) and any tool **not** listed
  are always allowed for callers with adapter read access.
- When `toolAccess` is omitted or `enabled` is `false`, behaviour is unchanged (any caller with read
  access may invoke any tool).

So a `crm.user` can list and read, but only a `crm.writer` (or owner/admin) can create/update/delete,
and nobody can purge the audit log through the gateway.

---

## 3. Rate-limiting destructive tools (layered)

Rate limiting is **layered**: a coarse edge limiter for per-tenant fairness/abuse protection, plus a
fine-grained in-gateway limiter that understands which calls are destructive.

### 3a. In-gateway limiter (per-user, tool-aware)

Built into the gateway and **off by default**. Destructive `tools/call` requests (as classified by the
adapter's `destructiveTools`) are charged against a separate, stricter per-user budget so reads and
writes can be limited independently. Configure via the `RateLimiting` section (or `RateLimiting__*`
env vars / ConfigMap entries):

```jsonc
"RateLimiting": {
  "Enabled": true,
  "WindowSeconds": 60,
  "PermitsPerWindowPerUser": 120,            // all MCP calls per user / minute
  "DestructivePermitsPerWindowPerUser": 10,  // destructive tool calls per user / minute
  "QueueLimit": 0                            // 0 = reject immediately with 429 + Retry-After
}
```

Exhausting a budget returns `429 Too Many Requests` with a `Retry-After` header.

### 3b. Edge limiter (per-tenant, coarse)

The cloud deployment fronts the gateway with an Azure load balancer, so the natural place for coarse
limits is **Azure API Management** (APIM) or **Azure Front Door**. Example APIM inbound policy:

```xml
<inbound>
  <rate-limit-by-key calls="600" renewal-period="60"
                     counter-key="@(context.Request.Headers.GetValueOrDefault("Authorization","anon"))" />
  <quota-by-key calls="50000" renewal-period="86400"
                counter-key="@(context.Subscription?.Id ?? "anon")" />
</inbound>
```

If you instead expose the gateway through an NGINX ingress, use
`nginx.ingress.kubernetes.io/limit-rps` / `limit-rpm` annotations for the equivalent coarse limit.

The edge layer can't see *which* tool is being called (the MCP method is in the request body), which
is exactly why the in-gateway layer exists: combine both for defense in depth.

---

## 4. End-to-end example: governed D365 with rate limits

```json
{
  "name": "d365",
  "externalUrl": "https://contoso.crm.dynamics.com/mcp",
  "externalHeaders": { "Authorization": "Bearer ${D365_TOKEN}" },
  "requiredRoles": ["crm.user"],
  "toolAccess": {
    "enabled": true,
    "destructiveTools": ["create_record", "update_record", "delete_record"],
    "allowedRolesForDestructiveTools": ["crm.writer"]
  }
}
```

With `RateLimiting:Enabled=true`, a `crm.writer` can call `delete_record` up to
`DestructivePermitsPerWindowPerUser` times per window; a `crm.user` is denied destructive tools
outright; and everyone shares the general per-user budget for reads.
