from __future__ import annotations

import os
import re
from pathlib import Path
from typing import Union

from bs4 import BeautifulSoup

FileSource = Union[str, os.PathLike]
Source = Union[str, os.PathLike, bytes]

_MARKDOWNIFY_OPTIONS = {
    "heading_style": "ATX",
    "bullets": "-",
}

DEFAULT_OUTPUT_DIR = Path("docs") / "converted"

_IMAGE_TAGS = [
    "img",
    "picture",
    "source",
    "svg",
    "canvas",
    "image",
    "embed",
    "object",
    "iframe",
]

def _save_markdown_output(
    markdown: str, output_dir: FileSource | None, output_stem: str
) -> Path | None:
    if output_dir is None:
        return None
    directory = Path(os.fspath(output_dir))
    directory.mkdir(parents=True, exist_ok=True)
    output_path = directory / f"{output_stem}.md"
    output_path.write_text(markdown, encoding="utf-8")
    return output_path

def _existing_file(source: FileSource) -> Path:
    path = Path(os.fspath(source))
    if not path.exists():
        raise FileNotFoundError(f"File not found: {path}")
    if not path.is_file():
        raise IsADirectoryError(f"Expected a file but got a directory: {path}")
    return path

def _read_text_file(path: Union[str, os.PathLike]) -> str:
    data = Path(os.fspath(path)).read_bytes()
    return data.decode("utf-8-sig", errors="replace")

def _sanitize_html(html: str, *, promote_table_header: bool = False) -> str:
    soup = BeautifulSoup(html, "html.parser")

    for element in soup.find_all(["script", "style", "noscript", "template", "head"]):
        element.decompose()

    for element in soup.find_all(_IMAGE_TAGS):
        element.decompose()

    if promote_table_header:
        for table in soup.find_all("table"):
            first_row = table.find("tr")
            if first_row is not None and first_row.find("th") is None:
                for cell in first_row.find_all("td"):
                    cell.name = "th"

    return str(soup)

def _tidy_markdown(markdown: str) -> str:
    text = markdown.replace("\r\n", "\n").replace("\r", "\n")
    text = re.sub(r"[ \t]+\n", "\n", text)
    text = re.sub(r"\n{3,}", "\n\n", text)
    text = text.strip("\n").rstrip()
    return text + "\n" if text else ""


def _tidy_text(text: str) -> str:
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    text = re.sub(r"[ \t]+\n", "\n", text)
    text = re.sub(r"\n{3,}", "\n\n", text)
    return text.strip()
