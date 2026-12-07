from __future__ import annotations

import mammoth
from markdownify import markdownify

from document_conversion_common import (
    _MARKDOWNIFY_OPTIONS,
    DEFAULT_OUTPUT_DIR,
    FileSource,
    _existing_file,
    _sanitize_html,
    _save_markdown_output,
    _tidy_markdown,
)

__all__ = ["convert_docx_to_markdown"]

def convert_docx_to_markdown(source: FileSource, *, output_dir: FileSource | None = DEFAULT_OUTPUT_DIR) -> str:
    path = _existing_file(source)
    with open(path, "rb") as f:
        result = mammoth.convert_to_html(
            f,
            convert_image=mammoth.images.img_element(lambda image: {}),
        )
        html = result.value

    html = _sanitize_html(html, promote_table_header=True)
    markdown = _tidy_markdown(markdownify(html, **_MARKDOWNIFY_OPTIONS))
    _save_markdown_output(markdown, output_dir, path.stem)
    return markdown
