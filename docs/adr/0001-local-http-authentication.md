# Require Bearer authentication for local HTTP

Date: 2026-11-21

A loopback listener is reachable by other accounts on the same machine, and Host and Origin checks
do not authenticate them. Require an environment-supplied Bearer token for local HTTP while keeping
stdio unchanged and the exact Development health probes anonymous for AppHost readiness.

## Considered options

- **The authorization of the MCP specification.** It is optional and needs an OAuth authorization
  server that issues and checks tokens. For a server that one person starts on their own machine,
  that is a second service to run.
- **Keep HTTP unauthenticated.** This keeps client setup simple but gives any local caller access to
  the tool endpoint.
- **Restrict product tools to stdio.** This avoids granting tool access through HTTP but removes
  those tools from the local Streamable HTTP workflow.

## Consequences

HTTP clients must send the credential in an `Authorization: Bearer` header. The AppHost generates a
secret parameter by default so local orchestration can still start the product and run readiness
checks. The [local HTTP exposure contract](../architecture/server-and-transports.md#local-http-exposure)
owns the request boundary. Revisit this decision when the MCP standard offers a local authorization
mechanism that the target clients support.
