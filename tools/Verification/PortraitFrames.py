"""Extract review frames from a known matching authoring movie, without re-timing it."""
import argparse
from fractions import Fraction
import hashlib
import json
import math
from pathlib import Path
import subprocess
import sys


def frame_numbers(report, video, extras):
    stream, = video["streams"]
    try:
        rate = Fraction(stream["avg_frame_rate"])
        real_rate = Fraction(stream["r_frame_rate"])
    except ZeroDivisionError as exc:
        raise ValueError("Movie has an undefined frame rate") from exc
    count = report["frames"]
    if [stream["width"], stream["height"]] != report["canvas"] or int(stream["nb_frames"]) != count:
        raise ValueError("Movie size or number of frames differs from the review")
    if rate <= 0 or not math.isfinite(report["fps"]) or abs(float(rate) - report["fps"]) > 1e-5 or real_rate != rate:
        raise ValueError("Movie must have the same fixed frame rate as the model")
    times = [float(r["best_effort_timestamp_time"]) for r in video["frames"]]
    if len(times) != count or any(not math.isfinite(t) or abs(t - i / float(rate)) > .0001 for i, t in enumerate(times)):
        raise ValueError("Movie is shifted, incomplete or not sampled at fixed intervals")
    selected = set(report["inspectionFrames"])
    if any(type(i) is not int or not 0 <= i < count for i in [*selected, *extras]):
        raise ValueError("Frame outside the movie")
    for i in extras:
        selected.update((i + d) % count for d in (-1, 0, 1))
    if not selected:
        raise ValueError("No frames selected")
    return sorted(selected)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def extract(report_path, movie, out, ffmpeg, extra):
    report = json.loads(report_path.read_text(encoding="utf-8-sig"))
    probe = ffmpeg.with_name("ffprobe" + ffmpeg.suffix)
    metadata = subprocess.check_output([
        str(probe), "-v", "error", "-select_streams", "v:0", "-show_entries",
        "stream=width,height,avg_frame_rate,r_frame_rate,nb_frames:frame=best_effort_timestamp_time",
        "-of", "json", str(movie)])
    selected = frame_numbers(report, json.loads(metadata), extra)
    out.mkdir(parents=True, exist_ok=False)
    expression = "+".join(f"eq(n\\,{i})" for i in selected)
    subprocess.run([str(ffmpeg), "-nostdin", "-n", "-v", "error", "-i", str(movie),
                    "-map", "0:v:0", "-vf", "select=" + expression, "-fps_mode", "passthrough",
                    "-start_number", "0", str(out / "seq%06d.png")], check=True)
    for i, frame in enumerate(selected):
        (out / f"seq{i:06}.png").rename(out / f"F{frame:06}.png")
    manifest = {"review": digest(report_path), "movie": digest(movie), "frames": selected,
                "fps": report["fps"], "source": movie.name}
    (out / "frames.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"{len(selected)} frames extracted into {out}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("movie", type=Path)
    parser.add_argument("out", type=Path, help="New directory only")
    parser.add_argument("--ffmpeg", type=Path, required=True, help="ffmpeg executable next to ffprobe")
    parser.add_argument("--at", type=int, nargs="+", default=[], help="Additional zero-based frames")
    args = parser.parse_args()
    try:
        extract(args.report, args.movie.resolve(strict=True), args.out, args.ffmpeg.resolve(strict=True), args.at)
    except (ValueError, OSError, TypeError, KeyError, subprocess.CalledProcessError) as exc:
        print(f"Cannot extract frames: {exc}", file=sys.stderr)
        sys.exit(2)
