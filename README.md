# TMS Backend

Central management backend for the TMS game library system. Acts as the auth hub for all
services and orchestrates remote game machines (emulation stations) over gRPC.

## What it does

- **Authentication** — issues JWT access + refresh tokens (RSA-signed, RS256). Users log in
  with username/password; tokens carry role claims (`Administrator`, `Researcher`, `Guest`).
- **User management** — admin-only CRUD for users and role assignments.
- **Remote PC orchestration** — game machines self-register via `POST /api/pcs/register`;
  the backend dials them over gRPC to import/delete games and kiosks, ping for health, and
  read live state.
- **Catalogue** — game/kiosk catalogue browsing (placeholder-backed until the remote store
  spec is finalized).
- **JWKS endpoint** — exposes the RSA public key at `/.well-known/jwks.json` so stations
  can verify tokens without holding any secret.

## Quick start

### Prerequisites

- .NET 10 SDK
- PostgreSQL (local or remote)

### Run

```sh
dotnet run
```

On first startup the app:

1. Generates an RSA key pair (if `keys/jwt-private.pem` doesn't exist) — see
   [RSA key management](#rsa-key-management) below.
2. Applies EF Core migrations to PostgreSQL.
3. Seeds the roles (`Administrator`, `Researcher`, `Guest`) and a bootstrap admin user.

The API is served on **http://localhost:5238**.

### Default admin credentials (development)

| | |
|---|---|
| Username | `admin` |
| Password | `ChangeMe#2026` |

**Change these in `appsettings.json` (`Seed` section) or via environment variables before
any real deployment.**

## Configuration

All settings live in `appsettings.json` and can be overridden with environment variables
(e.g. `Jwt__KeyId`, `ConnectionStrings__Database`).

| Section | Key | Default | Purpose |
|---------|-----|---------|---------|
| `ConnectionStrings:Database` | | `Host=localhost;...` | PostgreSQL connection string |
| `Jwt:Issuer` | | `tms-backend` | JWT issuer claim |
| `Jwt:Audience` | | `tms-clients` | JWT audience claim |
| `Jwt:PrivateKeyPath` | | `keys/jwt-private.pem` | RSA private key file (PEM) |
| `Jwt:KeyId` | | `tms-jwt-2026-01` | Key ID (`kid` header + JWKS) |
| `Jwt:AccessTokenLifetimeMinutes` | | `15` | Access token lifetime |
| `Jwt:RefreshTokenLifetimeDays` | | `7` | Refresh token lifetime |
| `Seed:AdminUserName` | | `admin` | Bootstrap admin username |
| `Seed:AdminPassword` | | `ChangeMe#2026` | Bootstrap admin password |
| `Grpc:AgentPort` | | `6001` | Port remote stations listen on for gRPC |
| `PcRegistration:Secret` | | (dev placeholder) | Shared secret for PC registration |

## Assistant and MCP

The Assistant uses Ollama for chat completions and document embeddings. Set `Chat__OllamaUrl`
to the server root (default `http://192.168.22.54:11434/`). The bundled defaults use `qwen3.8:latest`
for chat and `nomic-embed-text` for embeddings. Set `Chat__Model`, `Chat__EmbeddingModel`, and
`Chat__ContextWindow` to match the deployment. Set `Chat__ApiKey` for chat providers that require
a bearer credential and `Chat__SupportsImages` if the configured chat model accepts image inputs.
[Ollama OpenAI compatibility](https://docs.ollama.com/api/openai-compatibility)

The worker uses an isolated Python environment. On the deployment host, from the backend directory:

```sh
python3 -m venv .venv
.venv/bin/python -m pip install -r MCPTools/RAG/requirements.txt
```

The backend selects `.venv/bin/python` on Linux or `.venv\Scripts\python.exe` on Windows.
Use `Chat__PythonExecutable` to point at a different isolated interpreter. Keep
`Chat__DataDirectory` on persistent storage for originals and Chroma indexes. This deployment
uses one backend instance per data directory. Chat uploads support UTF-8 TXT and Markdown up to
2 MiB per file by default.

Selecting a CollectiveAccess Digital Object queues its file for download from the configured
`RemoteStorageOptions` bucket and indexing. Set `ArtefactFolder`, `PlayableFolder`,
`ModificationFolder`, and `ParatextFolder` in that section if your archive uses different prefixes.
The picker follows Works and Work Versions to their Paratexts. It offers files classified as
unplayable paratexts in a supported format, including eligible files without a Work under
**Other archive documents**. Indexed files are keyed by Digital Object ID.
Archive indexing supports UTF-8 TXT, Markdown, CSV, TSV, text-based PDF, DOCX, HTML, and XLSX.
It caches the original and indexes passages once per record. `Chat__MaxArchiveDocumentBytes`
defaults to 64 MiB.
Image-only PDFs and other files without extractable text report an indexing error. The Assistant
searches selected files for passages and uses CollectiveAccess GraphQL for catalogue metadata or
details missing from those passages.

Set `Chat__PublicUiUrl` to the public TMS UI root so tool results can link to the original.
Serve `/mcp` over HTTPS and forward the public scheme to the backend. For chat event streams,
keep proxy buffering disabled and set the proxy read timeout above the 15-second keep-alive interval.

In **Account**, create a personal token scoped to `documents:read`. Set the secret as
`TMS_MCP_TOKEN` in Codex's environment and register the endpoint:

```sh
codex mcp add tms --url https://<tms-host>/mcp --bearer-token-env-var TMS_MCP_TOKEN
```

MCP search includes indexed archive documents by default. Ask Codex to search shared uploads or
specify a particular upload to retrieve uploaded documents.

## RSA key management

JWTs are signed with **RSA (RS256)** — asymmetric signing. The private key never leaves this
machine; remote stations fetch only the public key via the JWKS endpoint to verify tokens.

### Automatic generation (default)

On first startup, if the file at `Jwt:PrivateKeyPath` doesn't exist, the app generates a
new 2048-bit RSA key pair and writes the private key to that path in PEM format:

```
keys/jwt-private.pem   ← private key (owner-only permissions on Unix, gitignored)
```

The public key is derived from the private key and served at `/.well-known/jwks.json`.

### Manual generation

You can generate a key pair yourself (e.g. for a fresh deployment or rotation):

```sh
# Generate a 2048-bit RSA private key in PEM format
openssl genrsa -out keys/jwt-private.pem 2048

# Restrict permissions (Unix)
chmod 600 keys/jwt-private.pem
```

Or with .NET:

```sh
dotnet fsi -e '
  let rsa = System.Security.Cryptography.RSA.Create(2048)
  System.IO.File.WriteAllText("keys/jwt-private.pem", rsa.ExportRSAPrivateKeyPem())
'
```

Then point `Jwt:PrivateKeyPath` at the file and set a unique `Jwt:KeyId`.

### Key rotation

To rotate keys without invalidating all sessions immediately:

1. Generate a new key pair and save it to a new file (e.g. `keys/jwt-private-2026-02.pem`).
2. Update `Jwt:PrivateKeyPath` to the new file and change `Jwt:KeyId` to a new value
   (e.g. `tms-jwt-2026-02`). New tokens are signed with the new key.
3. Restart the backend.
4. The JWKS endpoint currently serves a single key. For a transition period, you can
   extend `JwksEndpoints.cs` to serve both old and new public keys — clients select the
   right key by the `kid` header in each JWT.
5. Once all tokens signed with the old key have expired (15 minutes), remove the old key.

### Distributing the public key to stations

Remote stations (emulation-station) fetch the public key automatically from:

```
GET http://<tms-backend-host>:5238/.well-known/jwks.json
```

They cache it locally and refresh periodically, so they keep verifying tokens even if this
backend is temporarily unreachable. No secret is ever shared — only the public key.

## API overview

All endpoints require authentication by default (fallback policy). Exceptions:
`POST /api/auth/login`, `POST /api/auth/refresh`, `POST /api/pcs/register`,
`GET /.well-known/jwks.json`.

| Group | Endpoints | Access |
|-------|-----------|--------|
| Auth | `POST /api/auth/login`, `POST /api/auth/refresh` | Anonymous |
| Users | `GET/POST /api/users`, `GET/PUT/DELETE /api/users/{id}`, roles | Administrator |
| Remote PCs | `POST /api/pcs/register`, `GET /api/pcs`, `DELETE /api/pcs/{id}` | Register: shared secret; rest: Administrator |
| PC state | `GET /api/pcs/health`, `GET /api/pcs/{id}/games`, `GET /api/pcs/{id}/kiosks` | Administrator |
| Catalogue | `GET /api/catalogue/games`, `GET /api/catalogue/kiosks` | Administrator |
| Orchestration | `POST /api/games/import`, `POST /api/games/delete`, `POST /api/kiosks/import`, `POST /api/kiosks/delete`, `POST /api/pcs/{id}/copy` | Administrator |
| JWKS | `GET /.well-known/jwks.json` | Anonymous |

## Remote PC registration

Game machines register themselves — there is no admin form for this:

```sh
curl -X POST http://localhost:5238/api/pcs/register \
  -H "X-Registration-Secret: <PcRegistration:Secret>" \
  -H "Content-Type: application/json" \
  -d '{ "deviceId": "my-machine-id" }'
```

The backend captures the request's source IP and uses it (plus `Grpc:AgentPort`, default
`6001`) as the machine's gRPC address. Responses: `201` (registered), `401` (wrong secret),
`409` (device ID already registered — the machine should hard-fail and prompt the admin).

See [`../TMS_AGENT.md`](../TMS_AGENT.md) for the full agent-side contract notes.

## Roles

| Role | Purpose |
|------|---------|
| `Administrator` | Full access: user management, PC management, all orchestration |
| `Researcher` | External system role; gates which games a user may play on a station |
| `Guest` | External system role; same as above |

Roles are seeded at startup. Every user must hold at least one role. Role claims travel
inside the JWT and reach game machines as `allowedRoles` on imported packages.

## Project structure

```
tms-backend/
├── Program.cs                    # Composition root
├── Auth/                         # JWT options, RSA key provider, token service, roles
├── Data/                         # EF Core context, seeder, entities
├── Endpoints/                    # Minimal API groups (auth, users, pcs, catalogue, ...)
├── Grpc/                         # gRPC client: channel factory, agent clients
├── Catalogue/                    # Game/kiosk catalogue interfaces + placeholders
├── Extensions/                   # DI registration extensions
├── Migrations/                   # EF Core migrations
├── Protos/tms_agent.proto        # gRPC contract (source of truth)
└── keys/                         # RSA private key (gitignored)
```

## Development

```sh
dotnet build
dotnet run                        # applies migrations + seeds on startup
dotnet ef migrations add <Name>   # add a migration (dotnet-ef is in the .NET 10 SDK)
```

A reachable PostgreSQL is required for running. The connection string is in
`ConnectionStrings:Database` (or the `ConnectionStrings__Database` environment variable).

See [`AGENTS.md`](AGENTS.md) for agent-specific conventions and layout details.
