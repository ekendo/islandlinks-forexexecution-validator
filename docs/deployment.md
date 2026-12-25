# Validator hosting

Run the local API on loopback for development. For a deployment, build with `docker build -f src/ForexExecution.Validator.Api/Dockerfile -t forex-validator .` and terminate HTTPS at a reverse proxy or managed ingress. Keep the container HTTP listener internal and use `/ready` for the health probe. Build Android against the public HTTPS origin of the service you operate.

Validation requests include the entered trade data and active rules. The API contains no trade store and sends no-store responses. Configure ingress and hosting telemetry to avoid capturing request bodies. Explain the operator’s actual data retention to users of a hosted deployment.
