from __future__ import annotations

import os
from pathlib import Path

from markdownify import markdownify

from document_conversion_common import (
    _MARKDOWNIFY_OPTIONS,
    DEFAULT_OUTPUT_DIR,
    FileSource,
    Source,
    _read_text_file,
    _sanitize_html,
    _save_markdown_output,
    _tidy_markdown,
)

__all__ = ["convert_html_to_markdown"]

def convert_html_to_markdown(source: Source, *, output_dir: FileSource | None = DEFAULT_OUTPUT_DIR) -> str:
    html = _read_html_source(source)
    html = _sanitize_html(html, promote_table_header=True)
    markdown = _tidy_markdown(markdownify(html, **_MARKDOWNIFY_OPTIONS))
    _save_markdown_output(markdown, output_dir, _html_output_stem(source))
    return markdown

def _html_output_stem(source: Source) -> str:
    if isinstance(source, bytes):
        return "html"
    if isinstance(source, os.PathLike):
        return Path(os.fspath(source)).stem or "html"
    if isinstance(source, str):
        try:
            path = Path(source)
            if path.exists() and path.is_file():
                return path.stem or "html"
        except (OSError, ValueError):
            pass
    return "html"

def _read_html_source(source: Source) -> str:
    if isinstance(source, bytes):
        return source.decode("utf-8-sig", errors="replace")
    if isinstance(source, os.PathLike):
        return _read_text_file(source)

    if isinstance(source, str):
        try:
            path = Path(source)
            if path.exists() and path.is_file():
                return _read_text_file(path)
        except (OSError, ValueError):
            pass
        return source

    raise TypeError(
        f"got {type(source)!r}."
    )
