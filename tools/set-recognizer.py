"""Free, optional set recognition helper. Emits one JSON object per stdout line."""

from __future__ import annotations

import argparse
import asyncio
import json
import math
import os
import pathlib
import subprocess
import sys

from aiohttp_retry import ExponentialRetry
from shazamio import Shazam
from shazamio.client import HTTPClient
from shazamio.exceptions import RateLimited
from transition_detector import detect

SAMPLE_SECONDS = 12
RECOGNITION_TIMEOUT_SECONDS = 12


def emit(kind: str, **fields: object) -> None:
    print(json.dumps({"type": kind, **fields}, ensure_ascii=True), flush=True)


def audio_file(workdir: pathlib.Path) -> pathlib.Path | None:
    for path in sorted(workdir.glob("source.*")):
        if path.is_file() and path.suffix.lower() in {".m4a", ".webm", ".opus", ".mp3", ".ogg", ".mp4"}:
            return path
    return None


def fetch_audio(args: argparse.Namespace, workdir: pathlib.Path) -> pathlib.Path:
    if args.audio:
        path = pathlib.Path(args.audio).resolve()
        if not path.is_file():
            raise RuntimeError("Local audio file is unavailable.")
        return path
    cached = audio_file(workdir)
    if cached:
        emit("stage", value="cached-audio")
        return cached
    emit("stage", value="downloading-audio")
    command = [args.yt_dlp, "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-warnings",
               "--quiet", "--max-filesize", "700M", "-f", "bestaudio[abr<=96]/bestaudio/best", "-o", str(workdir / "source.%(ext)s"),
               "--", args.url]
    try:
        result = subprocess.run(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=600, check=False)
    except subprocess.TimeoutExpired as exc:
        raise RuntimeError("Audio download timed out.") from exc
    if result.returncode != 0 or not (path := audio_file(workdir)):
        raise RuntimeError("Could not fetch public audio for recognition.")
    return path


def positions(start: int, end: int, interval: int, limit: int) -> list[int]:
    if end - start < SAMPLE_SECONDS or limit < 1:
        return []
    first = max(0, start + min(20, max(0, (end - start - SAMPLE_SECONDS) // 4)))
    values = list(range(first, end - SAMPLE_SECONDS + 1, interval))
    last = end - SAMPLE_SECONDS
    if last > first and (not values or last - values[-1] >= interval // 2):
        values.append(last)
    values = sorted(set(values))
    if len(values) <= limit:
        return values
    if limit == 1:
        return [values[len(values) // 2]]
    return [values[round(index * (len(values) - 1) / (limit - 1))] for index in range(limit)]


def spread(values: list[int], limit: int) -> list[int]:
    values = sorted(set(values))
    if len(values) <= limit:
        return values
    if limit == 1:
        return [values[len(values) // 2]]
    return [values[round(index * (len(values) - 1) / (limit - 1))] for index in range(limit)]


def parse_known_spans(encoded: str, duration: int) -> list[tuple[int, int]]:
    spans = []
    if len(encoded) > 1600:
        return spans
    for item in encoded.split(",")[:80]:
        try:
            a, b = (int(value) for value in item.split(":"))
            if 0 <= a < b <= duration and b - a >= SAMPLE_SECONDS:
                spans.append((a, b))
        except ValueError:
            continue
    return sorted(spans)


def sample_plan(start: int, end: int, rescan: bool, known_spans: list[tuple[int, int]]) -> list[int]:
    interval = max(30, math.ceil((end - start) / 78)) if rescan else max(60, math.ceil((end - start) / 64))
    if rescan:
        return positions(start, end, interval, 16)
    if not known_spans:
        return positions(start, end, interval, 48)
    known = [(max(start, a), min(end, b)) for a, b in known_spans if b > start and a < end]
    known = [(a, b) for a, b in known if b - a >= SAMPLE_SECONDS]
    known_points = spread([a + min(20, max(0, (b - a - SAMPLE_SECONDS) // 2)) for a, b in known], 48)
    gaps = []
    cursor = start
    for a, b in known:
        if a - cursor >= SAMPLE_SECONDS:
            gaps.append((cursor, a))
        cursor = max(cursor, b)
    if end - cursor >= SAMPLE_SECONDS:
        gaps.append((cursor, end))
    gap_candidates = []
    for a, b in gaps:
        gap_candidates.extend(positions(a, b, max(45, math.ceil((b - a) / 6)), 8))
    gap_points = spread(gap_candidates, min(32, 64 - len(known_points)))
    prioritized = []
    for index in range(max(len(gap_points), len(known_points))):
        if index < len(gap_points):
            prioritized.append(gap_points[index])
        if index < len(known_points):
            prioritized.append(known_points[index])
    return list(dict.fromkeys(prioritized))


def sample_audio(ffmpeg: str, source: pathlib.Path, path: pathlib.Path, position: int) -> bool:
    command = [ffmpeg, "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-ss", str(position),
               "-i", str(source), "-t", str(SAMPLE_SECONDS), "-vn", "-ac", "1", "-ar", "16000", str(path)]
    try:
        result = subprocess.run(command, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=35, check=False)
        return result.returncode == 0 and path.is_file() and path.stat().st_size > 2000
    except (OSError, subprocess.TimeoutExpired):
        return False


def match(result: dict, position: int) -> dict | None:
    track = result.get("track") or {}
    if not isinstance(track, dict):
        return None
    title = track.get("title")
    if not isinstance(title, str) or not title.strip():
        return None
    artist = track.get("subtitle") if isinstance(track.get("subtitle"), str) else ""
    images = track.get("images") if isinstance(track.get("images"), dict) else {}
    reference = track.get("url") if isinstance(track.get("url"), str) else None
    artwork = images.get("coverart") if isinstance(images.get("coverart"), str) else None
    raw_matches = result.get("matches") or []
    offset = None
    if isinstance(raw_matches, list) and raw_matches and isinstance(raw_matches[0], dict):
        value = raw_matches[0].get("offset")
        try:
            candidate = float(value)
            if math.isfinite(candidate) and 0 <= candidate <= 600:
                offset = candidate
        except (TypeError, ValueError):
            pass
    estimated = max(0, round(position - offset)) if offset is not None else position
    return {"position": position, "start": estimated, "artist": artist[:200], "title": title[:200],
            "matches": min(len(raw_matches), 99) if isinstance(raw_matches, list) else 0,
            "reference": reference, "artwork": artwork}


async def recognize(args: argparse.Namespace, source: pathlib.Path, workdir: pathlib.Path) -> None:
    start = max(0, args.start)
    end = min(args.duration, args.end if args.end is not None else args.duration)
    points = sample_plan(start, end, args.rescan, parse_known_spans(getattr(args, "known_spans", ""), args.duration))
    if not points:
        emit("done", found=0)
        return
    emit("stage", value="recognizing-audio", total=len(points))
    semaphore = asyncio.Semaphore(2)
    completed = 0
    found = 0
    queried = 0
    sampled = 0
    cached_count = 0
    checked: set[str] = set()
    failed_queries = 0
    unavailable = False
    rate_limited = False
    ramped = False
    cache_path = workdir / "recognition-cache.json"
    source_key = f"{source.stat().st_size}:{source.stat().st_mtime_ns}:{SAMPLE_SECONDS}"
    cache: dict[str, dict] = {}
    try:
        if cache_path.is_file() and cache_path.stat().st_size < 200_000:
            saved = json.loads(cache_path.read_text(encoding="utf-8"))
            if isinstance(saved, dict) and saved.get("source") == source_key and isinstance(saved.get("hits"), dict):
                cache = saved["hits"]
                if isinstance(saved.get("checked"), list):
                    checked = {str(value) for value in saved["checked"]
                               if isinstance(value, str) and len(value) <= 5 and value.isascii() and value.isdecimal()
                               and int(value) <= args.duration}
    except (OSError, ValueError, TypeError):
        pass

    async with (
        HTTPClient(retry_options=ExponentialRetry(
            attempts=2, max_timeout=2, statuses={500, 502, 503, 504})) as client,
        Shazam(http_client=client) as shazam,
    ):
        async def one(position: int) -> None:
            nonlocal completed, found, queried, sampled, cached_count, failed_queries, unavailable, rate_limited, ramped
            async with semaphore:
                if isinstance(cache.get(str(position)), dict):
                    emit("track", **cache[str(position)])
                    cached_count += 1
                    found += 1
                    completed += 1
                    emit("progress", done=completed, total=len(points))
                    return
                if str(position) in checked:
                    cached_count += 1
                    completed += 1
                    emit("progress", done=completed, total=len(points))
                    return
                if unavailable:
                    failed_queries += 1
                    completed += 1
                    emit("progress", done=completed, total=len(points))
                    return
                sample = workdir / f"sample-{position}.wav"
                try:
                    if await asyncio.to_thread(sample_audio, args.ffmpeg, source, sample, position):
                        sampled += 1
                        for attempt in range(2):
                            try:
                                result = await asyncio.wait_for(shazam.recognize(str(sample)), timeout=RECOGNITION_TIMEOUT_SECONDS)
                                if isinstance(result, dict):
                                    queried += 1
                                    if queried >= 8 and not ramped:
                                        semaphore.release()
                                        semaphore.release()
                                        ramped = True
                                    checked.add(str(position))
                                    if hit := match(result, position):
                                        emit("track", **hit)
                                        cache[str(position)] = hit
                                        found += 1
                                break
                            except RateLimited:
                                rate_limited = unavailable = True
                                failed_queries += 1
                                break
                            except Exception:
                                if attempt == 0:
                                    await asyncio.sleep(0.75)
                                else:
                                    failed_queries += 1
                                    if queried == 0 and failed_queries >= 4:
                                        unavailable = True
                finally:
                    sample.unlink(missing_ok=True)
                    completed += 1
                    emit("progress", done=completed, total=len(points))

        await one(points[0])
        if len(points) > 1:
            await asyncio.gather(*(one(position) for position in points[1:]))
    if sampled == 0 and cached_count == 0:
        raise RuntimeError("Could not sample the downloaded audio.")
    if queried == 0 and cached_count == 0:
        if rate_limited:
            raise RuntimeError("Audio recognition service is rate limited. Try again later.")
        raise RuntimeError("Audio recognition service is unavailable. Try again later.")
    try:
        temporary_cache = cache_path.with_suffix(".tmp")
        temporary_cache.write_text(json.dumps({"source": source_key, "hits": cache, "checked": sorted(checked)}, ensure_ascii=True), encoding="utf-8")
        os.replace(temporary_cache, cache_path)
    except OSError:
        pass
    emit("done", found=found, failed=failed_queries, rate_limited=rate_limited)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--url")
    parser.add_argument("--audio")
    parser.add_argument("--workdir")
    parser.add_argument("--duration", type=int)
    parser.add_argument("--start", type=int, default=0)
    parser.add_argument("--end", type=int)
    parser.add_argument("--rescan", action="store_true")
    parser.add_argument("--known-spans", default="")
    parser.add_argument("--transitions-only", action="store_true")
    parser.add_argument("--yt-dlp", default="yt-dlp.exe")
    parser.add_argument("--ffmpeg", default="ffmpeg.exe")
    args = parser.parse_args()
    if args.self_test:
        emit("ready", engine="ShazamIO")
        return 0
    if not args.workdir or not args.duration or args.duration < 12 or args.duration > 14400 or not (args.url or args.audio):
        emit("error", message="Invalid or unsupported set input.")
        return 2
    workdir = pathlib.Path(args.workdir).resolve()
    workdir.mkdir(parents=True, exist_ok=True)
    try:
        source = fetch_audio(args, workdir)
        if args.transitions_only:
            emit("stage", value="finding-transitions")
            suggestions = detect(source, args.ffmpeg, workdir, args.duration)
            for candidate in suggestions:
                emit("transition", **candidate)
            emit("done", found=len(suggestions))
            return 0
        asyncio.run(recognize(args, source, workdir))
        return 0
    except Exception as exc:
        emit("error", message=str(exc)[:200])
        return 1


if __name__ == "__main__":
    sys.exit(main())
