from __future__ import annotations

import os
from pathlib import Path

import whisper

from document_conversion_common import (
    DEFAULT_OUTPUT_DIR,
    FileSource,
    _existing_file,
)

__all__ = ["transcribe_audio"]

# Whisper model used for transcription: tiny, base, small, medium, large-v3, turbo.
# "small" is the smallest model that handles Czech reasonably well.
DEFAULT_WHISPER_MODEL = "large-v3"

_MODEL_CACHE: dict[str, whisper.Whisper] = {}


def _load_model(name: str) -> whisper.Whisper:
    if name not in _MODEL_CACHE:
        _MODEL_CACHE[name] = whisper.load_model(name)
    return _MODEL_CACHE[name]


def _format_timestamp(seconds: float) -> str:
    total_ms = max(0, int(round(seconds * 1000)))
    hours, remainder = divmod(total_ms, 3_600_000)
    minutes, remainder = divmod(remainder, 60_000)
    secs, millis = divmod(remainder, 1000)
    return f"{hours:02d}:{minutes:02d}:{secs:02d}.{millis:03d}"


def _save_text_output(
    text: str, output_dir: FileSource | None, output_stem: str
) -> Path | None:
    if output_dir is None:
        return None
    directory = Path(os.fspath(output_dir))
    directory.mkdir(parents=True, exist_ok=True)
    output_path = directory / f"{output_stem}.txt"
    output_path.write_text(text, encoding="utf-8")
    return output_path


def transcribe_audio(
    source: FileSource,
    output_dir: FileSource | None = DEFAULT_OUTPUT_DIR,
    *,
    model_name: str = DEFAULT_WHISPER_MODEL,
    language: str | None = None,
    initial_prompt: str | None = None,
    beam_size: int = 5,
) -> str:
    """Transcribe an audio or video file with Whisper.

    Returns the transcript as a string with one line per segment in the form
    ``timestamp: text`` and saves it as a .txt file into ``output_dir``.
    Requires ffmpeg to be available on the system PATH.

    Tips for better accuracy (e.g. Czech):
    - use a larger ``model_name`` ("small", "medium", "large-v3" or "turbo"),
    - set ``language`` explicitly ("cs") instead of auto-detection,
    - pass a Czech ``initial_prompt`` to help with punctuation and spelling.
    """
    path = _existing_file(source)
    model = _load_model(model_name)
    result = model.transcribe(
        str(path),
        language=language,
        initial_prompt=initial_prompt,
        beam_size=beam_size,
        fp16=model.device.type != "cpu",
        verbose=None,
    )

    lines = []
    last_text: str | None = None
    for segment in result.get("segments") or []:
        text = (segment.get("text") or "").strip()
        # Whisper sometimes repeats the same segment in loops (music, noise).
        if not text or text == last_text:
            continue
        last_text = text
        timestamp = _format_timestamp(float(segment.get("start", 0.0)))
        lines.append(f"{timestamp}: {text}")

    transcript = "\n".join(lines)
    if not transcript:
        transcript = (result.get("text") or "").strip()

    _save_text_output(transcript, output_dir, path.stem)
    return transcript
