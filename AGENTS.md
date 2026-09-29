# AGENTS.md

Internal management backend for a game library system (TMS). Acts as the auth hub for all
services and orchestrates game machines over gRPC (packages themselves are produced by an
external packaging system).

## Stack

- .NET 10, ASP.NET Core minimal APIs
- EF Core 10 + Npgsql (PostgreSQL), migrations in `Migrations/`
- ASP.NET Identity with Guid keys + JWT bearer auth
- gRPC client (`Grpc.Net.Client`, `Grpc.Net.ClientFactory`) — contracts not finalized yet

## Commands

```sh
dotnet build
dotnet ef migrations add <Name>   # dotnet-ef is built into the .NET 10 SDK
dotnet run                        # applies migrations + seeds on startup
```

A reachable Postgres is required for running (connection string in `ConnectionStrings:Database`).

## Layout

- `Program.cs` — composition root; DI extensions live in `Extensions/ServiceCollectionExtensions.cs`
- `Auth/` — JWT options, token service (refresh rotation + reuse detection), role/policy constants
- `Data/` — `AppDbContext`, `DbSeeder`, entities in `Data/Entities/`
- `Endpoints/` — minimal API groups (`/api/auth`, `/api/users`, `/api/packages`)
- `Grpc/` — channel factory keyed by logical node names from `Grpc:Nodes` config

## Conventions

- **Default-deny auth:** a fallback policy requires authentication everywhere; only
  `POST /api/auth/login` and `POST /api/auth/refresh` are anonymous. All management
  endpoints require the `Administrator` policy. Keep new endpoints admin-only unless
  explicitly decided otherwise.
- Guid identifiers everywhere. The single exception: `PackagePublicationStatus.PackageId`
  (external natural key, unique-indexed); its Guid surrogate PK stays internal.
- `PublicationStatus` is a native PostgreSQL enum (`publication_status`), set up via
  `MapEnum` in `AddDatabase`.
- Options classes are validated with `AddOptionsWithValidateOnStart` + DataAnnotations.
- Prefer .NET minimal API endpoint groups and `IServiceCollection` extension methods
  (`.AddX()`) for anything larger than a few lines.
- Comments only for non-obvious information (rationale, gotchas); no restating of names.
