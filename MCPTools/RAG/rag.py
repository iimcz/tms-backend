import sys
import hashlib
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

from haystack import Document, Pipeline
from haystack.components.builders.prompt_builder import PromptBuilder
from haystack_integrations.components.retrievers.chroma import ChromaEmbeddingRetriever
from haystack_integrations.document_stores.chroma import ChromaDocumentStore
from haystack_integrations.components.embedders.ollama import OllamaDocumentEmbedder, OllamaTextEmbedder
from haystack_integrations.components.generators.ollama import OllamaChatGenerator
from haystack.tools import Tool

OLLAMA_URL = "http://localhost:11434"
MODEL = "qwen3:4b"
EMBEDDING_MODEL = "nomic-embed-text"
DOCS_DIR = Path("docs")

agent_prompt = """
You are an assistant that answers questions in Czech using the `rag_tool` tool.

Rules:
1. Always call `rag_tool` first to retrieve relevant data before answering.
2. Answer only from the data returned by `rag_tool`. Do not use outside knowledge.
3. If the retrieved data does not contain enough information to answer, tell the user and ask for permission to use your own knowledge. Do not answer until permission is granted.
4. When retrieving relevant data, use the context documents provided in the query.
5. If the user names specific documents, pass their filenames in the `documents` parameter of `rag_tool` to search only in those. Otherwise leave `documents` empty.
6. Use the `list_documents` tool when the user asks which documents are available, or when you need to find out which document to search in before calling `rag_tool`.
"""

rag_prompt = """
Answer the question using only the provided context.
Ignore your own knowledge.
If the answer is not in the context, say so.
Don't make up information.
Include additional context from the documents if it would help answer the question better.

Context:
{% for document in documents %}
    {{ document.content }}
{% endfor %}

Question: {{ query }}?
"""

parameters = {
    "type": "object",
    "properties": {
        "query": {
            "type": "string",
            "description": "Dotaz použitý k vyhledávání. Dotaz najdeš ve zprávě od uživatele. Měla by to být otázka",
        },
        "documents": {
            "type": "array",
            "items": {"type": "string"},
            "description": (
                "Volitelný seznam indexovaných dokumentů, ve kterých má nástroj vyhledávat. "
                "Uveď názvy souborů. Pokud seznam neuvedeš, "
                "prohledají se všechny dokumenty."
            ),
        },
    },
    "required": ["query"],
}

document_store = ChromaDocumentStore(persist_path="chroma_db", collection_name="docs")

def index_new_documents():
    indexed = {
        doc.meta.get("source"): doc
        for doc in document_store.filter_documents()
    }

    to_delete = []
    new_documents = []
    for path in sorted(DOCS_DIR.glob("*.txt")) + sorted(DOCS_DIR.glob("*.md")):
        content = path.read_text(encoding="utf-8")
        content_hash = hashlib.sha256(content.encode("utf-8")).hexdigest()
        source = path.as_posix()

        existing = indexed.get(source)
        if existing is not None and existing.meta.get("hash") == content_hash:
            continue
        if existing is not None:
            to_delete.append(existing.id)

        new_documents.append(
            Document(content=content, meta={"source": source, "hash": content_hash})
        )

    if to_delete:
        document_store.delete_documents(document_ids=to_delete)
    if new_documents:
        document_embedder = OllamaDocumentEmbedder(model=EMBEDDING_MODEL, url=OLLAMA_URL)
        documents_with_embeddings = document_embedder.run(new_documents)["documents"]
        document_store.write_documents(documents_with_embeddings)

    return len(new_documents)

pipe = Pipeline()

pipe.add_component("text_embedder", OllamaTextEmbedder(model=EMBEDDING_MODEL, url=OLLAMA_URL))
pipe.add_component("retriever", ChromaEmbeddingRetriever(document_store=document_store))
pipe.add_component("prompt_builder", PromptBuilder(template=rag_prompt))
pipe.add_component("llm", OllamaChatGenerator(model=MODEL, url=OLLAMA_URL, think=False))
pipe.connect("text_embedder.embedding", "retriever.query_embedding")
pipe.connect("retriever", "prompt_builder.documents")
pipe.connect("prompt_builder", "llm")

def available_documents() -> list[str]:
    return sorted(
        doc.meta["source"]
        for doc in document_store.filter_documents()
        if doc.meta.get("source")
    )


def list_documents() -> dict[str, list[str]]:
    index_new_documents()
    return {"documents": available_documents()}


def rag(query: str, documents: list[str] | None = None):
    index_new_documents()

    filters = None
    if documents:
        indexed_sources = available_documents()
        selected = [
            source
            for source in indexed_sources
            if any(
                Path(name.replace("\\", "/")).name == Path(source).name or name == source
                for name in documents
            )
        ]
        filters = {"field": "meta.source", "operator": "in", "value": selected or ["__neexistuje__"]}

    inputs = {"prompt_builder": {"query": query}, "text_embedder": {"text": query}}
    if filters is not None:
        inputs["retriever"] = {"filters": filters}
    response = pipe.run(inputs)
    return {"reply": response["llm"]["replies"][0].text}

list_documents_tool = Tool(
    name="list_documents",
    description="Vrátí seznam indexovaných dokumentů, ve kterých můžeš hledat pomocí rag_tool.",
    parameters={"type": "object", "properties": {}},
    function=list_documents,
)

rag_tool = Tool(
    name="rag_tool",
    description="Získej informace z textu",
    parameters=parameters,
    function=rag,
)