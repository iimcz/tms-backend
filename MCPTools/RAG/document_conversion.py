from __future__ import annotations

from pathlib import Path
from typing import Iterable, Optional

from document_conversion_common import DEFAULT_OUTPUT_DIR, FileSource, Source
from audio_transcript import DEFAULT_WHISPER_MODEL, transcribe_audio
from docx_conversion import convert_docx_to_markdown
from html_conversion import convert_html_to_markdown
from pdf_conversion import convert_pdf_to_markdown
from xlsx_conversion import convert_xlsx_to_markdown

__all__ = [
    "DocumentConversion",
    "convert_docx_to_markdown",
    "convert_xlsx_to_markdown",
    "convert_html_to_markdown",
    "convert_pdf_to_markdown",
    "transcribe_audio",
]

_CONVERTERS_BY_SUFFIX = {
    ".docx": "convert_docx_to_markdown",
    ".xlsx": "convert_xlsx_to_markdown",
    ".html": "convert_html_to_markdown",
    ".htm":  "convert_html_to_markdown",
    ".pdf":  "convert_pdf_to_markdown",
    ".mp3":  "transcribe_audio",
    ".wav":  "transcribe_audio",
    ".m4a":  "transcribe_audio",
    ".aac":  "transcribe_audio",
    ".flac": "transcribe_audio",
    ".ogg":  "transcribe_audio",
    ".opus": "transcribe_audio",
    ".wma":  "transcribe_audio",
    ".mp4":  "transcribe_audio",
    ".m4v":  "transcribe_audio",
    ".mkv":  "transcribe_audio",
    ".avi":  "transcribe_audio",
    ".mov":  "transcribe_audio",
    ".webm": "transcribe_audio",
    ".mpg":  "transcribe_audio",
    ".mpeg": "transcribe_audio",
}


class DocumentConversion:
    def convert_docx_to_markdown(self, source: FileSource, *, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> str:
        return convert_docx_to_markdown(source, output_dir=output_dir)

    def convert_xlsx_to_markdown(self,source: FileSource, *, sheet_names: Optional[Iterable[str]] = None, include_sheet_headings: bool = True, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> str:
        return convert_xlsx_to_markdown(source, sheet_names=sheet_names, include_sheet_headings=include_sheet_headings, output_dir=output_dir)

    def convert_html_to_markdown(self, source: Source, *, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> str:
        return convert_html_to_markdown(source, output_dir=output_dir)

    def convert_pdf_to_markdown(self, source: FileSource, *, page_header: bool = True, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> str:
        return convert_pdf_to_markdown(source, page_header=page_header, output_dir=output_dir)

    def transcribe_audio(self, source: FileSource, *, model_name: str = DEFAULT_WHISPER_MODEL, language: Optional[str] = None, initial_prompt: Optional[str] = None, beam_size: int = 5, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> str:
        return transcribe_audio(source, output_dir=output_dir, model_name=model_name, language=language, initial_prompt=initial_prompt, beam_size=beam_size)

    def convert_all(self, folder: FileSource = "docs", *, output_dir: FileSource = DEFAULT_OUTPUT_DIR) -> dict[Path, str]:
        root = Path(folder)
        if not root.exists():
            raise FileNotFoundError(f"Folder not found: {root}")
        if not root.is_dir():
            raise NotADirectoryError(f"Expected a directory: {root}")

        converted: dict[Path, str] = {}
        for path in sorted(root.iterdir()):
            if not path.is_file():
                continue
            converter_name = _CONVERTERS_BY_SUFFIX.get(path.suffix.lower())
            if converter_name is None:
                continue
            converter = getattr(self, converter_name)
            converted[path] = converter(path, output_dir=output_dir)
        return converted


if __name__ == "__main__":
    result = DocumentConversion().convert_all("docs")
    print(result)