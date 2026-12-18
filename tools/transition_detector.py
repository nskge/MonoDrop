"""Small, local audio-change detector. Its output is only a review suggestion."""

from __future__ import annotations

import array
import math
import pathlib
import subprocess
import wave

SAMPLE_RATE = 4000
MAX_SECONDS = 14400


def features(source: pathlib.Path, ffmpeg: str, workdir: pathlib.Path, duration: int) -> list[tuple[float, float, float, float, float]]:
    if duration < 30 or duration > MAX_SECONDS:
        raise ValueError("Unsupported set length for local cut point detection.")
    reduced = workdir / "transition-audio.wav"
    command = [ffmpeg, "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", str(source),
               "-t", str(duration), "-vn", "-ac", "1", "-ar", str(SAMPLE_RATE), "-c:a", "pcm_s16le", str(reduced)]
    try:
        result = subprocess.run(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                timeout=150, check=False)
        if result.returncode != 0 or not reduced.is_file() or reduced.stat().st_size > MAX_SECONDS * SAMPLE_RATE * 2 + 8192:
            raise RuntimeError("Could not inspect local audio changes.")
        values = []
        with wave.open(str(reduced), "rb") as audio:
            if audio.getnchannels() != 1 or audio.getframerate() != SAMPLE_RATE or audio.getsampwidth() != 2:
                raise RuntimeError("Could not inspect local audio changes.")
            for _ in range(min(duration, MAX_SECONDS)):
                chunk = audio.readframes(SAMPLE_RATE)
                if len(chunk) < SAMPLE_RATE * 2:
                    break
                samples = array.array("h")
                samples.frombytes(chunk)
                if samples.itemsize != 2:
                    raise RuntimeError("Could not inspect local audio changes.")
                low = mid = low_energy = mid_energy = high_energy = energy = zeroes = 0.0
                previous = samples[0]
                for sample in samples:
                    normalized = sample / 32768.0
                    low += 0.14 * (normalized - low)
                    mid += 0.39 * (normalized - mid)
                    low_energy += low ** 2
                    mid_energy += (mid - low) ** 2
                    high_energy += (normalized - mid) ** 2
                    energy += normalized ** 2
                    zeroes += (sample >= 0) != (previous >= 0)
                    previous = sample
                rms = math.sqrt(energy / SAMPLE_RATE)
                values.append((rms,
                               math.sqrt(low_energy / SAMPLE_RATE) / (rms + 0.001),
                               math.sqrt(mid_energy / SAMPLE_RATE) / (rms + 0.001),
                               math.sqrt(high_energy / SAMPLE_RATE) / (rms + 0.001),
                               zeroes / SAMPLE_RATE))
        if not values:
            raise RuntimeError("Could not inspect local audio changes.")
        return values
    except (OSError, subprocess.TimeoutExpired, wave.Error) as exc:
        raise RuntimeError("Could not inspect local audio changes.") from exc
    finally:
        reduced.unlink(missing_ok=True)


def suggest(values: list[tuple[float, float, float, float, float]], max_candidates: int = 12) -> list[dict]:
    if len(values) < 50 or max_candidates < 1:
        return []
    prefixes = [[0.0] for _ in range(5)]
    for frame in values:
        for index, number in enumerate(frame):
            prefixes[index].append(prefixes[index][-1] + number)

    def mean(index: int, start: int, end: int) -> float:
        return (prefixes[index][end] - prefixes[index][start]) / (end - start)

    candidates = []
    for second in range(20, len(values) - 20):
        before = mean(0, second - 8, second)
        after = mean(0, second, second + 8)
        if min(before, after) < 0.018:
            continue
        texture = sum(abs(math.log((mean(band, second, second + 8) + 0.002) /
                                   (mean(band, second - 8, second) + 0.002))) for band in (1, 2, 3))
        level = abs(math.log((after + 0.002) / (before + 0.002)))
        zeroes = abs(mean(4, second, second + 8) - mean(4, second - 8, second))
        score = 0.9 * texture + 0.3 * level + 0.8 * zeroes
        if score >= 0.65 and (texture >= 0.45 or texture >= 0.25 and level >= 0.8):
            candidates.append({"time": second, "strength": round(min(1.0, score / 2.5), 2), "reason": "sound-change"})

    index = 0
    while index < len(values):
        if values[index][0] >= 0.003:
            index += 1
            continue
        end = index
        while end < len(values) and values[end][0] < 0.003:
            end += 1
        if (2 <= end - index <= 20 and index >= 8 and end + 8 < len(values) and
                mean(0, index - 8, index) > 0.018 and mean(0, end, end + 8) > 0.018):
            candidates.append({"time": (index + end) // 2, "strength": 0.8, "reason": "brief-silence"})
        index = end

    chosen = []
    for candidate in sorted(candidates, key=lambda item: item["strength"], reverse=True):
        if all(abs(candidate["time"] - existing["time"]) >= 45 for existing in chosen):
            chosen.append(candidate)
        if len(chosen) >= min(max_candidates, 24):
            break
    return sorted(chosen, key=lambda item: item["time"])


def detect(source: pathlib.Path, ffmpeg: str, workdir: pathlib.Path, duration: int) -> list[dict]:
    return suggest(features(source, ffmpeg, workdir, duration))
