# Production publish verification

Publication succeeded into a fresh `%TEMP%\apollo-remediation-20261207\publish-<guid>` directory after the Angular production build. `publish-root.txt` and `verification-evidence.json` identify the final artifact. This is a local verification artifact, not a deployment.

Commands: `npm run build`, locked .NET restore and clean Debug/Release builds, then `dotnet publish backend/Apollo.Backend.csproj -c Release --no-restore -o <fresh-directory>`. The final backend commands add `-p:BaseOutputPath=dist/` to isolate verification outputs from a running Development server; no running user process was stopped. Publish exited 0. Debug and Release full test runs each executed `PublishedArtifactSmokeTests` against that actual Release artifact.

The artifact contains backend executable/DLL/dependencies, `appsettings.json` and built Angular HTML/JS/CSS/logo/favicon in `wwwroot`. Development settings are explicitly excluded by the project. Physical tests, tools, database artifacts, logs, nested bin/obj/dist output trees and `.env` files are absent. During isolated-output verification, old default build folders were initially included as content; explicit project exclusions and recursive Development-settings checks corrected that packaging defect before final qualification. Embedded export schemas and historical migrations remain in the existing assembly for compatibility; their presence is not authorization to run migrations. Runtime test doubles are excluded from the web project's compilation and no runtime mock extraction provider was introduced.

The smoke process starts `dotnet <publish>/Apollo.Backend.dll` with the publish directory as content root. It clears inherited environment configuration and supplies only process essentials plus explicit synthetic Production identity/Foundry/key settings, worker disabled and writeback disabled. It generates an ephemeral localhost certificate/private key in an owned temporary directory, pins that exact certificate in the test client, and removes it after shutting down the owned child. No certificate check is weakened in the application. It does not load Development user secrets, call readiness/database APIs, validate a live token or execute provider inference.

| Actual HTTP check | Result |
|---|---|
| HTTPS `/health/live` | 200; Production host became live |
| `/` | 200; actual Angular app-root HTML |
| Main JavaScript referenced by the HTML | 200; asset included and accessible |
| `/clinical-workspace/reload` | 200; SPA fallback HTML |
| `/api/v1/emr/auth/me` without credentials | 401; clinical access not exposed |
| Unknown `/api/...` path | 404; no accidental SPA API response |

An early smoke run exposed fallback authorization preventing static JS loading in Production. Public assets were moved inside the security pipeline after HTTPS/security-header enforcement and before authentication. API authentication/authorization and clinical-record boundaries remain in place. The repaired artifact passed the actual process smoke in both final suites.

The final artifact has 55 files, about 24.5 MB including dependencies. Exact byte totals, backend/asset hashes and file inventory are in structured verification evidence. No production secrets or clinical data were packaged by this remediation. Configuration defaults continue to select EHIS, disable writeback, disable the worker, disable automatic migration, and ship no institutional subject mappings/approval references.

Limits: this proves local x64 startup, packaging, SPA/static delivery and anonymous clinical rejection. It does not prove Linux/container hosting, actual institutional portal login, PostgreSQL schema readiness, EHIS/procedure privileges, real Foundry authentication, resource capacity, clinical qualification or production observability. The published host is not ready for institutional release merely because these HTTP checks pass.
