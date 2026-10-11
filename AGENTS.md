# AGENTS.md

Internal management backend for a game library system (TMS). Acts as the auth hub for all
services and orchestrates game machines over gRPC (packages themselves are produced by an
external packaging system).

## Stack

- .NET 10, ASP.NET Core minimal APIs
- EF Core 10 + Npgsql (PostgreSQL), migrations in `Migrations/`
- ASP.NET Identity with Guid keys + JWT bearer auth
- ASP.NET Identity with Guid keys + JWT bearer auth
- gRPC client (`Grpc.Net.Client`, `Grpc.Net.ClientFactory`) — contract in `Protos/tms_agent.proto`,
  generated stubs land in `tms_backend.Grpc` (snake_case RPC names stay snake_case in C#)
- JWT signing: **RSA (RS256)** — the private key is generated on first startup and stored
  in `Jwt:PrivateKeyPath` (PEM, owner-only on Unix). The public key is exposed at
  `/.well-known/jwks.json` so remote stations (emulation-station) can verify tokens
  without holding any secret. Key rotation: change `Jwt:KeyId` + `Jwt:PrivateKeyPath`.

## Commands

```sh
dotnet build
dotnet ef migrations add <Name>   # dotnet-ef is built into the .NET 10 SDK
dotnet run                        # applies migrations + seeds on startup
```

A reachable Postgres is required for running (connection string in `ConnectionStrings:Database`).

## Layout

- `Program.cs` — composition root; DI extensions live in `Extensions/ServiceCollectionExtensions.cs`
- `Auth/` — JWT options, token service (refresh rotation + reuse detection), RSA key
  provider (load/generate), role/policy constants
- `Data/` — `AppDbContext`, `DbSeeder`, entities in `Data/Entities/`
- `Endpoints/` — minimal API groups (`/api/auth`, `/api/users`, `/api/pcs`, plus the
  orchestration groups: catalogue in `CatalogueEndpoints.cs`, per-PC state in
  `PcStateEndpoints.cs`, import/delete/copy fan-outs in `ImportEndpoints.cs`; shared lookups
  in `OrchestrationHelpers.cs`; JWKS public-key endpoint in `JwksEndpoints.cs`
  (`/.well-known/jwks.json`, anonymous)
- `Grpc/` — channel factory dialing registered remote PCs (source IP + `Grpc:AgentPort`)
- `Catalogue/` — game/kiosk catalogue interfaces, URL-provider seam + placeholder
  implementations (store/URL-production specs pending)

## Conventions

- **Default-deny auth:** a fallback policy requires authentication everywhere; only
  `POST /api/auth/login`, `POST /api/auth/refresh` and `POST /api/pcs/register` are anonymous
  (the register endpoint authenticates via the shared `PcRegistration:Secret` header instead).
  All management endpoints require the `Administrator` policy. Keep new endpoints admin-only
  unless explicitly decided otherwise.
- Roles: `Administrator`, `Researcher`, `Guest` (`Auth/AppRoles.cs`), all seeded at startup.
  Every user must hold at least one role (enforced on create/role updates); the TMS UI stays
  admin-only, the other roles exist for external systems ingesting the same JWT.
- Game visibility is **not** tracked here - it lives in permission metadata inside the package
  itself and reaches target PCs as `AllowedRoles` on the import RPC.
- Guid identifiers everywhere. The exception: `RemotePc.DeviceId` (machine-assigned natural key,
  normalized to lower-invariant, unique-indexed); its Guid surrogate PK stays internal.
- Options classes are validated with `AddOptionsWithValidateOnStart` + DataAnnotations.
- Prefer .NET minimal API endpoint groups and `IServiceCollection` extension methods
  (`.AddX()`) for anything larger than a few lines.
- Comments only for non-obvious information (rationale, gotchas); no restating of names.
