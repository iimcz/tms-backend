from __future__ import annotations

from typing import List

import pypdf

from document_conversion_common import (
    DEFAULT_OUTPUT_DIR,
    FileSource,
    _existing_file,
    _save_markdown_output,
    _tidy_markdown,
    _tidy_text,
)

__all__ = ["convert_pdf_to_markdown"]

def convert_pdf_to_markdown(
    source: FileSource, *, page_header: bool = True, output_dir: FileSource | None = DEFAULT_OUTPUT_DIR
) -> str:
    path = _existing_file(source)
    reader = pypdf.PdfReader(str(path))

    if getattr(reader, "is_encrypted", False):
        try:
            decrypted = reader.decrypt("")
        except Exception as exc:
            raise ValueError(
                "PDF is encrypted and cannot be unlocked with an empty password."
            ) from exc
        if not decrypted:
            raise ValueError("PDF is encrypted; a password is required for conversion.")

    pages: List[str] = []
    has_text = False
    total = len(reader.pages)
    for index in range(total):
        page_number = index + 1
        try:
            raw = reader.pages[index].extract_text() or ""
            text = _tidy_text(raw)
            note = ""
        except Exception:
            text = ""
            note = "_(failed to extract text from page)_"

        parts = []
        if page_header:
            parts.append(f"## Page {page_number}")
        if text:
            has_text = True
            parts.append(text)
        if note:
            parts.append(note)
        if not page_header and not text and not note:
            continue
        pages.append("\n\n".join(parts))

    markdown = _tidy_markdown("\n\n".join(pages)) if has_text else ""
    _save_markdown_output(markdown, output_dir, path.stem)
    return markdown
