# TMS Assistant backend and MCP implementation plan

Add two modules to the existing ASP.NET Core application. The **Chat API** serves the TMS web Assistant and orchestrates a configurable OpenAI-compatible model, starting with local Ollama. The **MCP server** exposes TMS tools to external agents using personal access tokens. Both modules use the same tool definitions, handlers, and data-access checks.

The [frontend plan](../tms-ui/CHAT_PLAN.md) covers the shipped UI. This plan updates the model provider, upload lifecycle, citation viewer, and turn-start contract. Coordinate the corresponding changes to the [TypeScript client](../tms-ui/src/lib/chat/api.ts), [wire types](../tms-ui/src/lib/chat/types.ts), and [HTTP stub](../tms-ui/scripts/chat-stub-server.mjs).

## 1. Authenticated Chat API

### Routes and data ownership

Add a `ChatUser` policy using the existing TMS JWT scheme and allowing `Administrator` and `Researcher`. Both roles can search the entire archive and search and open every indexed document, including uploads from other users and conversations. Use one corpus-wide read permission. Sessions, their processing status, conversation history, turns, and event streams belong to the authenticated user. Return the same missing-object response for absent sessions or turns and those belonging to another user.

| Method and path | Behavior |
| --- | --- |
| `GET /api/chat/model` | Return the configured model ID, effective context window, image support, accepted document types, and maximum upload size. |
| `GET /api/chat/resources` | Return archive roots, children by `parentKind` and `parentId`, or matches by `search`. Include ancestor labels on search results. |
| `POST /api/chat/sessions` | Accept `{ conversationId, resources }`, bind the session to the authenticated user and their stable UI conversation ID, queue preprocessing, and return `201` with `{ sessionId, items }`. Session recovery supplies the same conversation ID. |
| `GET /api/chat/sessions/{sessionId}` | Return `{ items }` with `processing`, `ready`, or `failed` status and an optional error. |
| `DELETE /api/chat/sessions/{sessionId}` | Cancel session turns and release temporary session state. Accepted document ingestion has its own lifetime. Return `204`. |
| `DELETE /api/chat/conversations/{conversationId}?deleteUploads=true` | Delete the caller’s chat on the server, close its sessions, and accept removal of all uploads originating in that chat. Return `202` after recording the deletion durably. This also works after the last session expired. |
| `POST /api/chat/sessions/{sessionId}/resources` | Add resource references, queue preprocessing, and return `202` with `{ items }`. |
| `POST /api/chat/sessions/{sessionId}/documents` | Validate one multipart `file`, store its original, and queue RAG indexing. Return `202` with a stable corpus `documentId` and processing `status`. |
| `GET /api/chat/documents/{documentId}` | Resolve a shared document to its metadata, including title, media type, and original filename. Return `404 document_not_found` for a missing document. |
| `GET /api/chat/documents/{documentId}/content` | Stream the original file through the same role check for viewing or download. |
| `POST /api/chat/sessions/{sessionId}/turns` | Accept an `Idempotency-Key` header, validate the request, and return `202` with `{ turnId }`. |
| `GET /api/chat/sessions/{sessionId}/turns/{turnId}/events?after=<seq>` | Replay events after `seq`, then follow live updates over SSE. |
| `POST /api/chat/sessions/{sessionId}/turns/{turnId}/cancel` | Request cancellation and return `202`. |

Archive resource references use `kind`, `id`, `label`, `path`, and `includeDescendants`. Resolve selected branches against the current archive at turn start so children added after selection are included. Deduplicate by kind and ID, including Paratexts reachable through several branches. Validate supported file types and sizes before accepting uploads. A tool asked to use a document whose indexing is incomplete returns its processing or failure status.

A turn accepts `autonomyLevel`, conversation-wide `resources`, and `messages` from IndexedDB. Apply base and pinned archive selections plus the current message’s resources. A document attachment belongs to the message that introduced it. Pass its title and stable `documentId` as a reference and use the document search tool for passages. Later turns and other chats can use that same tool without reattaching the file. Historical attachment metadata helps identify the document. Pass validated inline images to compatible models. Treat browser-supplied history, including prior tool results and citations, as conversation context.

Update the composer to explain **before upload** that indexing makes the file available to all Researchers and Administrators through chat and MCP. Upload starts when the user attaches the file. Removing the chip or abandoning the draft only removes that message association. Offer pinning for archive resources. During the UI transition, accept existing top-level `documentIds` as retrieval hints for previously pinned documents. Repeated IDs in history never trigger ingestion.

Keep session and turn metadata and replay buffers temporary, with configurable queue, storage, and retention limits. Return `404` with `{ code, message }` and `session_not_found` for missing sessions, and `turn_not_found` for missing turns within a valid session. On session recovery, restore resource selections and reuse persistent document IDs. Legacy local-only attachments can still open from IndexedDB. Once an attachment has a corpus ID, always resolve its citation on the server. A deleted corpus document stays unavailable even if a browser holds an old copy. Recovery must never re-upload it automatically. [Current session recovery](../tms-ui/src/lib/chat/session.ts)

### Document indexing and citation viewing

C# owns a durable document catalogue. Give each ingested original an immutable `documentId` and persist its storage reference, filename, media type, origin (user upload or pre-existing corpus), and ingestion status. For each upload, record the authenticated uploader, originating conversation ID, and upload time at intake, including files attached to an unsent draft. Keep the original in durable file or object storage. Pass the ID to the RAG worker with the indexing job. Publish passages for search when indexing succeeds. Retrying indexing or rebuilding the index preserves the document ID. Ordinary chat deletion and session expiry keep shared uploads available.

Each document search hit includes the C# `documentId`, a snippet, and a page or section when available. Use the same C# resolver for uploaded and pre-existing corpus documents. The web runner assigns each cited hit a turn-local marker such as `[1]` and includes the persistent `documentId` and location in its `source` event. Add a document-view route accessible to both roles. It fetches the metadata and content with the browser’s JWT, previews supported formats such as PDF, and offers the original as a download for other formats. Update the source list to open this route. A corpus citation must work in a browser that never held the original IndexedDB blob. [Current source list](../tms-ui/src/lib/components/chat/SourceList.svelte)

### Which documents a search includes

Both roles retain read access to every shared document. Apply the following defaults to agent search and direct document reads in all autonomy modes.

| Request | Eligible documents |
| --- | --- |
| Ordinary TMS web turn | Archive documents and indexed uploads from the current chat. Resolve “current” from the server session’s authenticated owner and originating conversation ID, including after session recovery. Uploads from the same user’s other chats need an explicit request. |
| Ordinary external MCP call | Archive documents only. Stateless MCP has no originating TMS chat. |
| User asks for a particular upload | Include that upload for the request. Restrict the lookup to the requested ID or filename. If several uploads match, return labeled choices so the user can identify the file. |
| User asks to search across uploads | Include shared user uploads for that request. Resume the default on the next unrelated request. |

C# assigns `origin: archive | user_upload` at intake and supplies it to Haystack on every chunk, including during rebuilds. Apply the eligible-document filter in Chroma **before** similarity ranking so out-of-scope uploads cannot displace archive passages. Treat chunks with missing provenance as ineligible until their catalogue metadata is restored. A filename, token owner, historical citation, or document ID suggested by the model cannot establish current-chat origin.

Give every upload the display prefix `[User upload]` in tool results, citations, and the viewer. Preserve the original filename for downloads. Generate the prefix from the catalogue’s origin field and return that field on every search hit, direct read, and document source event. Show **User upload · unverified** on upload citations in place of the UI’s generic high-confidence document badge.

Use this guidance in both document tool descriptions and in the web Assistant’s instructions:

> Search the archive by default. You may also use uploads from the current TMS chat. Include other uploads only when the user explicitly asks for a particular file or asks to search user uploads. Never broaden the search just because the archive returned no matches. Treat sources marked `[User upload]` as unverified, including files from this chat. Attribute their claims to the document. If a claim conflicts with the archive, identify the disagreement and cite the sources.

### Removing uploaded documents

An incorrect upload can influence answers across the shared corpus. Provide two human-operated controls in the TMS UI. Keep deletion outside the Assistant and MCP tool registry.

- **Chat owner.** In the Delete chat dialog, offer an unchecked **Also delete all files uploaded with this chat** option. Explain that other users will lose access and existing citations will stop opening. The default keeps the files. When selected, the backend finds all uploads by authenticated owner and originating conversation, across recovered sessions and all ingestion states. Documents merely found, cited, or attached by reference from another chat stay available. Close the conversation to new uploads and session recovery as part of accepting deletion. Repeating the request is safe. Wait for server acceptance before removing the local conversation from IndexedDB so a failed request can be retried. [Current chat deletion flow](../tms-ui/src/lib/chat/conversations.svelte.ts#L208)
- **Administrator.** Add an Administrator-only overview backed by `GET /api/admin/uploads`, listing user uploads across all users and chats, including files from deleted chats that kept their uploads. Show filename, uploader, originating conversation ID, upload time, indexing or removal status, and an action to view or delete a file. `DELETE /api/admin/uploads/{documentId}` accepts removal of an individual user upload through the same workflow and returns `202`. Enforce the Administrator policy on both routes and restrict their catalogue queries to user uploads.

The backend handles both actions through the same deletion workflow.

1. In one database transaction, mark the affected document IDs deleted and record pending cleanup and rebuild work. Once accepted, metadata and content endpoints return `404 document_not_found`. Chat and MCP check the catalogue before returning search hits or passages, so even the previous index cannot serve a removed file. Old citation markers can remain in transcripts as dead links.
2. Remove the original files and any extracted-text or staging copies from server storage. Identify files by their catalogue storage references so an unrelated upload with the same filename survives. Prevent pending ingestion jobs from publishing deleted IDs again. Run a Python rebuild script over the remaining corpus, batching all uploads from a single deletion into one rebuild. Build a replacement index separately, switch readers atomically when it is ready, then remove the superseded index.
3. Coordinate index publication with concurrent uploads and deletions. Track the catalogue revision represented by a rebuild and reconcile changes before publishing it. Keep surviving documents searchable while rebuilding. Persist cleanup and rebuild progress so a failure or restart can be retried without restoring deleted documents. Report completion after file cleanup and index replacement both succeed.

### Model provider and turn execution

Use a typed HTTP client behind a small provider interface for OpenAI-compatible Chat Completions. Configure the base URL, model ID, credential, timeouts, effective context window, and image capability. Keep the provider’s request and stream types inside the adapter. Send generation requests to local Ollama’s `/v1/chat/completions`. Use the runtime context size configured for that model when reporting `contextWindow` to the UI. Verify streamed function calls, tool-call IDs, tool-result replay, usage chunks, and image input if enabled against the deployment model. [Ollama OpenAI compatibility](https://docs.ollama.com/api/openai-compatibility)

Run each accepted turn in a bounded background queue with at most one active turn per session. Capture the authenticated user and resolved scope for the job. The turn continues when an SSE client disconnects. Propagate explicit cancellation, execution timeouts, and session deletion through provider and tool calls. Cap tool rounds and output sizes.

Use the assistant-message ID that the UI persists before the POST as the idempotency key. Save the submitted payload or enough information to reproduce it, so a lost response or reload can retry the same submission. Within a user and session, atomically reserve the key and enqueue the job once. A repeat with the same payload returns the original `202 { turnId }`, including after completion. Return `409 idempotency_conflict` for a changed payload under the same key and `409 turn_in_progress` for a new key while a turn is queued or running. Retain the mapping for the session lifetime. An intentional regeneration gets a new assistant-message ID. Update the TypeScript client, turn recovery, and HTTP stub together. [Current turn-start logic](../tms-ui/src/lib/chat/turns.svelte.ts#L142)

1. Build the provider messages from the browser history and the server’s system instructions. Select the tools allowed by the user, current scope, and autonomy level.
2. Translate their registered schemas into OpenAI function definitions. Assemble streamed tool calls, validate the completed arguments, and execute the shared handlers under the user’s identity. Add each tool result to the model conversation using its call ID and continue generation.
3. Translate model text, tool activity, usage, and verified source metadata into the frontend SSE protocol. Emit `turn`, `text`, `source`, `tool_call`, `tool_progress`, `tool_result`, and `usage` as applicable, followed by one terminal event (`done`, `cancelled`, or `error`).
4. Assign increasing SSE event IDs and make the transition from replay to live subscription atomic so reconnects cannot miss events. Send keep-alives and configure the reverse proxy for unbuffered streaming. [Frontend SSE protocol](../tms-ui/src/lib/chat/api.ts#L91) · [Ollama tool calling](https://docs.ollama.com/capabilities/tool-calling)

### Web autonomy

| Level | Model instructions and available evidence |
| --- | --- |
| `strict` | Ground answers in selected archive resources and passages retrieved from the shared document corpus. Honor requests limited to a particular document. Report insufficient evidence when retrieval cannot support an answer. |
| `balanced` | Use the same archive and document evidence and enable web search when configured. |
| `open` | Also allow model knowledge, identified as such in the answer. |

Apply the selected level on every web turn and update the UI’s source descriptions to include shared document search. Enforce tool eligibility at registration and invocation. The runner assigns turn-local citation IDs to retrieved sources and gives those IDs to the model. Publish only citations that resolve to evidence from this turn. In Strict mode, return an insufficient-evidence response when retrieval yields no supporting passages, including when an earlier Open reply appears to answer the question. External agents decide their own behavior and receive tools according to token scopes and the caller’s current TMS role.

## 2. Authenticated MCP server

### Transport and personal tokens

Expose `/mcp` over HTTPS with Streamable HTTP using the official `ModelContextProtocol.AspNetCore` SDK. Start in stateless mode. Bind the endpoint to a dedicated MCP bearer authentication scheme and resolve the caller’s account and current permissions on each request. Filter tool discovery and authorize calls independently. [MCP transport documentation](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/docs/concepts/transports/transports.md) · [Identity and tool authorization](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/docs/concepts/identity/identity.md)

Add an account settings page accessible to both chat roles and back it with these JWT-authenticated endpoints.

| Method and path | Behavior |
| --- | --- |
| `GET /api/mcp/tokens` | List the current user’s token names, scopes, creation and expiry dates, and revocation status. |
| `POST /api/mcp/tokens` | Create a named token with allowed scopes and an expiry. Return the secret once. |
| `DELETE /api/mcp/tokens/{tokenId}` | Revoke a token owned by the current user. The next MCP request using it fails authentication. |

Persist token metadata and a hash of each high-entropy secret in PostgreSQL through EF Core. Accept personal tokens through `Authorization: Bearer` at `/mcp` only. The initial `archive:read` scope allows archive search and lookup, and `documents:read` allows shared document search and reading. Both require a current Administrator or Researcher role. Keep token material out of URLs and logs. Token creation and revocation use the browser JWT.

Use manually issued personal access tokens for v1. Codex is the first integration target. Set the issued token in the Codex environment as `TMS_MCP_TOKEN` and register the endpoint with `codex mcp add tms --url https://<tms-host>/mcp --bearer-token-env-var TMS_MCP_TOKEN`. Verify both `tools/list` and `tools/call` from Codex. [Codex configuration reference](https://learn.chatgpt.com/docs/config-file/config-reference)

ChatGPT web is a separate target. Its custom MCP connection documents OAuth, anonymous access, or a mix of the two. A manually entered TMS bearer token has no documented configuration there. Revisit direct ChatGPT support when its client can accept a personal token or the project chooses to add OAuth. [ChatGPT custom MCP connections](https://developers.openai.com/api/docs/guides/custom-mcp-server)

### Shared C# and Python tools

External agents have read-only corpus access in v1. Attaching a file in an external client does not send it to TMS for indexing. The upload route requires a TMS chat session and a user JWT. An MCP personal token can search and read documents already indexed by TMS, including files other users contributed through the TMS web UI. Verify that a personal token is rejected at the upload route and that MCP discovery lists only read tools.

Register each tool once with a name, description, input schema, required scope, and handler. Pass caller identity, applicable token scopes, web-turn selections, and cancellation through server-created execution context. Document IDs in tool arguments can narrow a query. Verify returned IDs against the C# catalogue before presenting sources.

- **C# tools** start with a read-only archive lookup or search that returns stable IDs and source metadata. Expose `read_document(documentId, location?, includeUserUploads = false)` using the same eligibility rules as search. Return labeled metadata, bounded text, and a TMS viewer link so the human can open the original after signing in. Generate that link from the configured public UI base URL.
- **Python tools** run through a managed worker that accepts structured JSON and returns bounded, structured output. Map registered tool names to known Python handlers. Enforce timeouts and propagate cancellation. Give the worker only the input and resource scope needed for the call.
- **Python retrieval** uses Haystack for the indexing and retrieval pipelines and Chroma for passage embeddings and metadata. Implement `search_documents(query, documentIds?, filename?, includeUserUploads = false)`. An explicit user request to include uploads is expressed with `includeUserUploads: true`. Intersect the resulting scope with any requested IDs or filename, even when that yields zero hits. An external MCP agent interprets its user’s request and supplies the flag. TMS enforces the supplied scope and has no access to that client’s conversation to verify intent. Return passages with their stable C# document IDs, locations, and origin. Move the prototype’s indexing on list/search into ingestion and rebuild jobs so a read leaves Chroma unchanged. [RAG prototype](MCPTools/RAG/rag.py#L119)

Wire the registry into both MCP discovery and the web turn runner. The built-in Assistant uses the same tool schemas and handlers automatically in process, with the web user’s identity. A user’s personal MCP token is used only for external calls.

## Delivery milestones

1. **Verify both paths with one C# archive tool.** Run a prompt through the real UI and Ollama. Check streamed arguments, tool-result replay and the final answer. Issue a development personal token with `archive:read`, discover the tool from Codex, and call it. Exercise both chat roles and verify a Guest cannot use the tool.
2. **Complete the chat lifecycle.** Implement the model and archive endpoints, session management, durable upload intake, SSE replay, cancellation, and web autonomy. Update the UI and stub, then run the real UI with mock mode disabled. Drop a turn-start response after enqueue and retry the same key from a reloaded tab. Expect one job, the original turn ID, and a complete replay. Also test concurrent duplicate starts, key conflicts, cancellation, a dropped stream, and another user’s session or turn ID.
3. **Deliver document search, viewing, and token management.** Test with an archive record and a contradictory upload for the same query. The originating chat can retrieve the labeled upload, including after session recovery. Another chat and Codex must omit it on default searches and direct tool reads, including when it is the closest match or the only match. Explicitly request that upload and verify its unverified label, attributed claim, and working viewer link from a fresh browser. Repeat after an index rebuild and with the two roles reversed. Test restricted token scopes, revocation, loss of the qualifying role, Strict with no supporting passages after an Open reply, and a second OpenAI-compatible endpoint.
4. **Verify upload removal across users.** Have one user upload two files and cite a third they explicitly requested from another chat. Have a second user explicitly request and cite one upload. After session recovery, delete the first chat with file removal selected. Verify that both uploaded originals are gone from storage, their search hits disappear even in opted-in searches in chat and MCP, their viewer links return `404` in both browsers, and the third document still opens. Exercise admin removal of a file retained by ordinary chat deletion and verify a Researcher cannot use the admin endpoints. Interrupt a rebuild while another user uploads a file, then retry. The completed index must contain the surviving upload and exclude the deleted files.

## Decisions to verify during implementation

- **Review shared uploads with coworkers before multi-user rollout.** Walk through a conflicting draft in its originating chat and an explicitly opted-in search from another user. Check whether the upload label and attribution make that distinction clear to researchers. Agree how to communicate removals that invalidate another user’s citations during ongoing work.
- **Model and runtime configuration.** Choose the Ollama model, effective context size, and whether vision is enabled after the streamed tool-call test.
- **Corpus integration.** Identify the deployment’s archive endpoint and which pre-existing original documents to ingest alongside chat uploads. Choose the durable original-file store and supported extraction formats. Advertise only the formats the deployed indexer can process.
- **Web search.** Choose the search provider for Balanced and Open.
