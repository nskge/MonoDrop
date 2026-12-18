"""Repeatable set-analysis measurements. Public live checks are opt-in."""

from __future__ import annotations

import argparse
import array
import importlib.util
import json
import math
import pathlib
import subprocess
import sys
import tempfile
import threading
import time
import wave
import xml.etree.ElementTree as ET

from transition_detector import detect

ROOT = pathlib.Path(__file__).resolve().parent.parent
CASES = pathlib.Path(__file__).resolve().parent / "benchmarks" / "sets.json"


def invoke(command: list[str], timeout: int) -> tuple[float, subprocess.CompletedProcess[str]]:
    started = time.perf_counter()
    result = subprocess.run(command, capture_output=True, text=True, timeout=timeout, check=False)
    return round(time.perf_counter() - started, 3), result


def fixture(path: pathlib.Path, mode: str) -> None:
    with wave.open(str(path), "wb") as output:
        output.setnchannels(1)
        output.setsampwidth(2)
        output.setframerate(4000)
        for second in range(180):
            values = array.array("h")
            for index in range(4000):
                if mode == "switch":
                    frequency = 120 if second < 90 else 1300
                    amplitude = 0.42
                elif mode == "silence":
                    frequency = 120
                    amplitude = 0 if 88 <= second < 91 else 0.42
                elif mode == "crossfade":
                    frequency = 120
                    amplitude = 0.42
                else:
                    frequency = 120
                    amplitude = 0.42
                a = math.sin(2 * math.pi * frequency * index / 4000)
                if mode == "crossfade":
                    blend = min(1, max(0, (second - 85) / 10))
                    b = math.sin(2 * math.pi * 1300 * index / 4000)
                    a = (1 - blend) * a + blend * b
                values.append(int(32767 * amplitude * a))
            output.writeframes(values.tobytes())


def offline(ffmpeg: pathlib.Path, ffprobe: pathlib.Path) -> dict:
    result: dict = {"profiles": {}}
    with tempfile.TemporaryDirectory(prefix="monodrop-benchmark-") as directory:
        workdir = pathlib.Path(directory)
        for mode in ("switch", "silence", "crossfade", "steady"):
            source = workdir / f"{mode}.wav"
            fixture(source, mode)
            started = time.perf_counter()
            markers = detect(source, str(ffmpeg), workdir, 180)
            duration = round(time.perf_counter() - started, 3)
            nearest = min((abs(marker["time"] - 90) for marker in markers), default=None)
            result["profiles"][mode] = {
                "analysis_seconds": duration, "suggestions": len(markers),
                "nearest_change_error_seconds": nearest if mode != "steady" else None,
                "false_positive_count": len(markers) if mode == "steady" else None
            }
        clip = workdir / "clip.mp3"
        seconds, cut = invoke([str(ffmpeg), "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
                               "-ss", "30", "-i", str(workdir / "switch.wav"), "-t", "12",
                               "-c:a", "libmp3lame", str(clip)], 30)
        if cut.returncode != 0:
            raise RuntimeError("Synthetic clip could not be generated.")
        _, probe = invoke([str(ffprobe), "-v", "error", "-show_entries", "format=duration", "-of", "json", str(clip)], 15)
        actual = float(json.loads(probe.stdout)["format"]["duration"])
        result["clip"] = {"processing_seconds": seconds, "expected_seconds": 12,
                          "actual_seconds": round(actual, 3), "absolute_error_seconds": round(abs(actual - 12), 3)}
    spec = importlib.util.spec_from_file_location("recognizer", ROOT / "tools" / "set-recognizer.py")
    recognizer = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(recognizer)
    result["sampling"] = {
        "old_full_limit": 66, "new_full_count": len(recognizer.sample_plan(0, 3600, False, [])),
        "old_rescan_limit": 24, "new_rescan_count": len(recognizer.sample_plan(0, 3600, True, [])),
        "known_track_and_gap_count": len(recognizer.sample_plan(0, 3600, False, [(0, 120), (1200, 1500), (3000, 3300)]))
    }
    return result


def normalize(value: str) -> str:
    return "".join(character.lower() for character in value if character.isalnum())


def live_case(case: dict, yt_dlp: pathlib.Path, ffmpeg: pathlib.Path, helper: pathlib.Path | None) -> dict:
    output: dict = {"name": case["name"], "url": case["url"], "reference": case["reference"]}
    command = [str(yt_dlp), "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--skip-download",
               "--dump-single-json", "--no-write-comments", "--no-warnings", "--", case["url"]]
    try:
        elapsed, metadata = invoke(command, 90)
    except subprocess.TimeoutExpired:
        output["metadata"] = {"status": "timeout", "seconds": 90}
        return output
    output["metadata"] = {"status": "ok" if metadata.returncode == 0 else "unavailable", "seconds": elapsed}
    if metadata.returncode != 0:
        return output
    try:
        duration = int(json.loads(metadata.stdout)["duration"])
    except (ValueError, KeyError, TypeError):
        output["metadata"]["status"] = "missing_duration"
        return output
    output["metadata"]["duration_seconds"] = duration
    if helper is None or duration < 12 or duration > 14400:
        output["audio"] = {"status": "skipped"}
        return output
    with tempfile.TemporaryDirectory(prefix="monodrop-benchmark-live-") as directory:
        command = [str(helper), "--url", case["url"], "--duration", str(duration), "--workdir", directory,
                   "--yt-dlp", str(yt_dlp), "--ffmpeg", str(ffmpeg)]
        started = time.perf_counter()
        process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                   text=True, encoding="utf-8", errors="replace")
        timer = threading.Timer(600, process.kill)
        timer.start()
        events = []
        try:
            for line in process.stdout:
                try:
                    events.append((time.perf_counter() - started, json.loads(line)))
                except ValueError:
                    pass
            code = process.wait()
        finally:
            timer.cancel()
            if process.poll() is None:
                process.kill()
        stages = {event.get("value"): elapsed for elapsed, event in events if event.get("type") == "stage"}
        tracks = [event for _, event in events if event.get("type") == "track"]
        done = next((event for _, event in reversed(events) if event.get("type") == "done"), {})
        expected = case["expected_partial"]
        confirmed = sum(any(normalize(hit.get("title", "")) == normalize(reference["title"]) and
                            abs(hit.get("start", -10000) - reference["time"]) <= 40 for hit in tracks)
                        for reference in expected)
        output["audio"] = {
            "status": "rate_limited" if done.get("rate_limited") else "ok" if code == 0 else "unavailable",
            "total_seconds": round(time.perf_counter() - started, 3),
            "download_seconds": round(stages.get("recognizing-audio", 0) - stages.get("downloading-audio", 0), 3)
            if "recognizing-audio" in stages and "downloading-audio" in stages else None,
            "recognition_seconds": round(time.perf_counter() - started - stages["recognizing-audio"], 3)
            if "recognizing-audio" in stages else None,
            "samples_planned": next((event.get("total") for _, event in events if event.get("type") == "stage" and
                                    event.get("value") == "recognizing-audio"), None),
            "predictions": len(tracks), "confirmed_against_partial_reference": confirmed,
            "reference_count": len(expected), "false_positive_count": None,
            "unverified_predictions": len(tracks) - confirmed
        }
    return output


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--live-metadata", action="store_true")
    parser.add_argument("--live-audio", action="store_true")
    parser.add_argument("--write", action="store_true")
    args = parser.parse_args()
    tool_root = ROOT / "artifacts" / "runtime" / "tools"
    ffmpeg = tool_root / "ffmpeg.exe"
    ffprobe = tool_root / "ffprobe.exe"
    yt_dlp = tool_root / "yt-dlp.exe"
    helper = tool_root / "set-recognizer.exe" if args.live_audio else None
    if not ffmpeg.is_file() or not ffprobe.is_file() or (args.live_metadata or args.live_audio) and not yt_dlp.is_file():
        parser.error("Prepare the pinned runtime tools first.")
    if args.live_audio and not helper.is_file():
        parser.error("Build the set-recognizer helper first.")
    project = ET.parse(ROOT / "MonoDrop.csproj").getroot()
    report = {"app_version": project.findtext("PropertyGroup/Version"),
              "reference_note": json.loads(CASES.read_text(encoding="utf-8"))["reference_note"],
              "offline": offline(ffmpeg, ffprobe), "live": []}
    if args.live_metadata or args.live_audio:
        for case in json.loads(CASES.read_text(encoding="utf-8"))["sets"]:
            report["live"].append(live_case(case, yt_dlp, ffmpeg, helper))
    if args.write:
        output = ROOT / "artifacts" / "benchmarks" / "latest.json"
        output.parent.mkdir(parents=True, exist_ok=True)
        output.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
        print(output)
    else:
        print(json.dumps(report, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    sys.exit(main())
