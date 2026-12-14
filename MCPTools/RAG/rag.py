import hashlib
import json
import os
import sys
from contextlib import redirect_stdout
from pathlib import Path

from haystack import Document, Pipeline
from haystack.document_stores.types import DuplicatePolicy
from haystack_integrations.components.embedders.ollama import OllamaDocumentEmbedder, OllamaTextEmbedder
from haystack_integrations.components.retrievers.chroma import ChromaEmbeddingRetriever
from haystack_integrations.document_stores.chroma import ChromaDocumentStore

from document_conversion import (
    convert_docx_to_markdown,
    convert_html_to_markdown,
    convert_pdf_to_markdown,
    convert_xlsx_to_markdown,
    transcribe_audio,
)

OLLAMA_URL = os.environ.get("TMS_OLLAMA_URL", "http://192.168.22.54:11434/").rstrip("/")
EMBEDDING_MODEL = os.environ.get("TMS_EMBEDDING_MODEL", "nomic-embed-text")
CHROMA_DIR = os.environ.get("TMS_CHROMA_DIR", "chroma_db")
PASSAGE_SIZE = 1200
PASSAGE_OVERLAP = 200
MAX_TEXT_CHARACTERS = 8_000_000
DOCUMENT_CONVERTERS = {
    "application/pdf": convert_pdf_to_markdown,
    "application/vnd.openxmlformats-officedocument.wordprocessingml.document": convert_docx_to_markdown,
    "text/html": convert_html_to_markdown,
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet": convert_xlsx_to_markdown,
    "audio/mpeg": transcribe_audio,
    "audio/wav": transcribe_audio,
    "audio/x-wav": transcribe_audio,
    "audio/mp4": transcribe_audio,
    "audio/x-m4a": transcribe_audio,
    "audio/aac": transcribe_audio,
    "audio/flac": transcribe_audio,
    "audio/ogg": transcribe_audio,
    "audio/opus": transcribe_audio,
    "audio/x-ms-wma": transcribe_audio,
    "video/mp4": transcribe_audio,
    "video/x-m4v": transcribe_audio,
    "video/x-matroska": transcribe_audio,
    "video/x-msvideo": transcribe_audio,
    "video/quicktime": transcribe_audio,
    "video/webm": transcribe_audio,
    "video/mpeg": transcribe_audio,
}


def document_text(path, media_type):
    converter = DOCUMENT_CONVERTERS.get(media_type)
    if converter is None:
        with path.open(encoding="utf-8-sig") as source:
            content = source.read(MAX_TEXT_CHARACTERS + 1)
    else:
        content = converter(path, output_dir=None)
    if len(content) > MAX_TEXT_CHARACTERS:
        raise ValueError("Document text exceeds the indexing limit")
    return content


def index_document(document_store, embedder, job):
    content = document_text(Path(job["path"]), job.get("mediaType"))
    content_hash = hashlib.sha256(content.encode("utf-8")).hexdigest()
    document_id = job["documentId"]
    passages = []
    for start in range(0, len(content), PASSAGE_SIZE - PASSAGE_OVERLAP):
        passage = content[start : start + PASSAGE_SIZE]
        if passage.strip():
            passages.append(
                Document(
                    id=f"{document_id}:{start}",
                    content=passage,
                    meta={
                        "documentId": document_id,
                        "origin": job["origin"],
                        "hash": content_hash,
                        "start": start,
                    },
                )
            )
        if start + PASSAGE_SIZE >= len(content):
            break
    for offset in range(0, len(passages), 32):
        embedded = embedder.run(passages[offset : offset + 32])["documents"]
        document_store.write_documents(embedded, policy=DuplicatePolicy.OVERWRITE)
    return len(passages)


def eligible_filter(document_ids):
    return {
        "operator": "AND",
        "conditions": [
            {"field": "meta.documentId", "operator": "in", "value": document_ids},
            {"field": "meta.origin", "operator": "in", "value": ["archive", "user_upload"]},
        ],
    }


def search_documents(document_store, job, filters):
    pipe = Pipeline()
    pipe.add_component("text_embedder", OllamaTextEmbedder(model=EMBEDDING_MODEL, url=OLLAMA_URL))
    pipe.add_component("retriever", ChromaEmbeddingRetriever(document_store=document_store))
    pipe.connect("text_embedder.embedding", "retriever.query_embedding")
    response = pipe.run(
        {
            "text_embedder": {"text": job["query"]},
            "retriever": {"filters": filters, "top_k": 5},
        }
    )
    return response["retriever"]["documents"]


def read_document(document_store, filters, location):
    if location is not None:
        filters["conditions"].append({"field": "meta.start", "operator": "==", "value": location})
    documents = document_store.filter_documents(filters=filters)
    return sorted(documents, key=lambda doc: doc.meta["start"])[:3]


def run(job):
    document_store = ChromaDocumentStore(persist_path=CHROMA_DIR, collection_name="docs")
    operation = job["operation"]
    if operation in ("index", "rebuild"):
        embedder = OllamaDocumentEmbedder(model=EMBEDDING_MODEL, url=OLLAMA_URL, progress_bar=False)
        if operation == "index":
            count = index_document(document_store, embedder, job["document"])
        else:
            count = sum(index_document(document_store, embedder, document) > 0 for document in job["documents"])
        return {"indexed": count, "passages": []}

    filters = eligible_filter(job["documentIds"])
    if operation == "search":
        documents = search_documents(document_store, job, filters)
    elif operation == "read":
        documents = read_document(document_store, filters, job.get("location"))
    else:
        raise ValueError("Unknown RAG operation")

    return {
        "passages": [
            {
                "documentId": document.meta["documentId"],
                "origin": document.meta["origin"],
                "start": document.meta["start"],
                "text": document.content,
            }
            for document in documents
        ]
    }


if __name__ == "__main__":
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    with redirect_stdout(sys.stderr):
        result = run(json.load(sys.stdin))
    print(json.dumps(result, ensure_ascii=False))
