from __future__ import annotations

from datetime import date, datetime, time, timedelta
from typing import Any, Iterable, List, Optional

import openpyxl

from document_conversion_common import (
    DEFAULT_OUTPUT_DIR,
    FileSource,
    _existing_file,
    _save_markdown_output,
    _tidy_markdown,
)

__all__ = ["convert_xlsx_to_markdown"]

_EMPTY_SHEET = "_(empty sheet)_"

def _is_empty_cell(value: Any) -> bool:
    if value is None:
        return True
    if isinstance(value, str) and value.strip() == "":
        return True
    return False

def _format_cell(value: Any) -> str:
    if value is None:
        return ""
    if isinstance(value, bool):
        return "TRUE" if value else "FALSE"
    if isinstance(value, (datetime, date, time)):
        return value.isoformat()
    if isinstance(value, timedelta):
        return str(value)
    if isinstance(value, float):
        if value.is_integer():
            return str(int(value))
        return repr(value)
    if isinstance(value, int):
        return str(value)

    text = str(value)
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    text = text.replace("\n", "<br>")
    text = text.replace("|", r"\|")
    return text.strip()

def _trim_table(rows: List[List[Any]]) -> List[List[Any]]:
    rows = [list(r) for r in rows]
    if not rows:
        return []

    max_len = max(len(r) for r in rows)
    rows = [r + [None] * (max_len - len(r)) for r in rows]

    rows = [r for r in rows if not all(_is_empty_cell(c) for c in r)]
    if not rows:
        return []

    width = max(len(r) for r in rows)

    while width > 0 and all(_is_empty_cell(r[0]) for r in rows):
        rows = [r[1:] for r in rows]
        width -= 1
    while width > 0 and all(_is_empty_cell(r[width - 1]) for r in rows):
        rows = [r[: width - 1] for r in rows]
        width -= 1

    return rows

def _render_markdown_table(rows: List[List[str]]) -> str:
    if not rows:
        return _EMPTY_SHEET
    width = max(len(r) for r in rows)
    padded = [r + [""] * (width - len(r)) for r in rows]

    header = padded[0]
    body = padded[1:]

    lines = [
        "| " + " | ".join(header) + " |",
        "| " + " | ".join(["---"] * width) + " |",
    ]
    lines.extend("| " + " | ".join(row) + " |" for row in body)
    return "\n".join(lines)

def _worksheet_to_markdown(ws: Any) -> str:
    raw_rows = [list(r) for r in ws.iter_rows(values_only=True)]
    trimmed = _trim_table(raw_rows)
    if not trimmed:
        return _EMPTY_SHEET
    formatted = [[_format_cell(cell) for cell in row] for row in trimmed]
    return _render_markdown_table(formatted)

def convert_xlsx_to_markdown(
    source: FileSource, *, sheet_names: Optional[Iterable[str]] = None,
    include_sheet_headings: bool = True, output_dir: FileSource | None = DEFAULT_OUTPUT_DIR,
) -> str:
    path = _existing_file(source)
    # Archive originals are stored under extensionless IDs.
    with path.open("rb") as stream:
        workbook = openpyxl.load_workbook(stream, data_only=True)

    wanted = set(sheet_names) if sheet_names is not None else None

    sections: List[str] = []
    has_cells = False
    try:
        for ws in workbook.worksheets:
            if wanted is not None and ws.title not in wanted:
                continue
            table = _worksheet_to_markdown(ws)
            has_cells |= table != _EMPTY_SHEET
            if include_sheet_headings:
                sections.append(f"## {ws.title}\n\n{table}")
            else:
                sections.append(table)
    finally:
        workbook.close()

    markdown = _tidy_markdown("\n\n".join(sections)) if has_cells else ""
    _save_markdown_output(markdown, output_dir, path.stem)
    return markdown
