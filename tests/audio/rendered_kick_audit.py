"""Offline transport audit of real music; not a phrase-quality or listening score.

Compare each incoming track's actual low-band attacks before/after the exact
Rubber Band settings used by RoomMixRenderer. No source files are changed.
Needs numpy and an FFmpeg build with rubberband.
"""
import argparse
import json
import subprocess
import tempfile
from pathlib import Path

import numpy as np


RUBBERBAND = None
TEMPO_ANCHORS = []
BAND = "low"


def decode(ffmpeg, source, start, duration, tempo=1.0):
    if tempo != 1 and RUBBERBAND:
        with tempfile.TemporaryDirectory(prefix="Cratebase-r3-audit-") as folder:
            original = str(Path(folder) / "in.wav")
            stretched = str(Path(folder) / "out.wav")
            subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-i", source,
                            "-af", f"atrim=start={start:.9f}:duration={duration:.9f},asetpts=PTS-STARTPTS",
                            "-ar", "44100", "-ac", "2", "-c:a", "pcm_f32le", original], check=True, capture_output=True, timeout=90)
            command = [RUBBERBAND, "--quiet", "--fine", "--centre-focus", "--tempo", str(tempo)]
            if TEMPO_ANCHORS:
                points = [(0, 0)]
                for source_ms, target_ms in TEMPO_ANCHORS:
                    s, t = round(source_ms * 44.1), round(target_ms * 44.1)
                    if s > points[-1][0] and t > points[-1][1] and s < duration * 44100 and t < duration / tempo * 44100:
                        points.append((s, t))
                points.append((round(duration * 44100), round(duration / tempo * 44100)))
                mapping = Path(folder) / "map.txt"
                mapping.write_text("".join(f"{s} {t}\n" for s, t in points), encoding="utf-8")
                command += ["--timemap", str(mapping)]
            subprocess.run(command + [original, stretched], check=True, capture_output=True, timeout=90)
            return decode(ffmpeg, stretched, 0, duration / tempo)
    filters = f"atrim=start={start:.9f}:duration={duration:.9f},asetpts=PTS-STARTPTS"
    if tempo != 1:
        filters += f",rubberband=tempo={tempo:.9f}:transients=crisp:detector=percussive:channels=together"
    filters += ",aresample=44100" + (",highpass=f=35,lowpass=f=180" if BAND == "low" else "")
    result = subprocess.run(
        [ffmpeg, "-nostdin", "-v", "error", "-threads", "2", "-i", source,
         "-af", filters, "-ac", "1", "-ar", "44100", "-f", "f32le", "pipe:1"],
        capture_output=True, check=True, timeout=90)
    audio = np.frombuffer(result.stdout, dtype="<f4").astype(np.float64)
    if not np.isfinite(audio).all():
        raise ValueError("Non-finite decoded audio")
    # 5-ms RMS, then positive change: same measurement on both versions.
    hop = 220
    count = len(audio) // hop
    rms = np.sqrt(np.mean(audio[:count * hop].reshape(count, hop) ** 2, axis=1))
    return np.maximum(0, rms - np.r_[np.zeros(2), rms[:-2]])


def peak(onset, at):
    step = 220 / 44100
    lo = max(2, round((at - .06) / step))
    hi = min(len(onset), round((at + .06) / step))
    if hi <= lo:
        return None
    index = lo + int(np.argmax(onset[lo:hi]))
    return index * step, float(onset[index])


def audit(row, ffmpeg):
    global TEMPO_ANCHORS
    plan = row["plan"]
    debug = json.loads(Path(row["file"] + ".debug.json").read_text(encoding="utf-8-sig"))
    evidence = debug.get("guidedB")
    if not evidence or not evidence["Grid"]["Reliable"]:
        return {"a": row["a"], "b": row["b"], "skipped": "No independent incoming kick evidence"}
    markers = plan["Markers"]
    tempo = plan["Tempo"]
    entry = markers["IncomingMs"] / 1000
    length = (markers["EndMs"] - markers["StartMs"]) / 1000
    TEMPO_ANCHORS = []
    other = debug.get("guidedA")
    if other and other["Grid"]["Reliable"]:
        for at in other["TimesMs"]:
            if markers["StartMs"] <= at < markers["EndMs"]:
                expected = markers["IncomingMs"] + (at - markers["StartMs"]) * tempo
                actual = min(evidence["TimesMs"], key=lambda t: abs(t - expected))
                if abs(actual - expected) <= 25:
                    TEMPO_ANCHORS.append((actual - markers["IncomingMs"], at - markers["StartMs"]))
    original = decode(ffmpeg, debug["b"]["RelativePath"], entry, (length + .1) * tempo)
    processed = decode(ffmpeg, debug["b"]["RelativePath"], entry, (length + .1) * tempo, tempo)
    measured = []
    for event in evidence["TimesMs"]:
        local = event / 1000 - entry
        if local / tempo < 1 or local / tempo > length - 1:
            continue
        before = peak(original, local)
        if before is None:
            continue
        after = peak(processed, before[0] / tempo)
        if after is not None:
            measured.append((before[0] / tempo, (after[0] - before[0] / tempo) * 1000, before[1]))
    if len(measured) < 20:
        return {"a": row["a"], "b": row["b"], "skipped": "Too few measurable low-band attacks"}
    strengths = np.array([p[2] for p in measured])
    points = np.array([p[:2] for p in measured if p[2] > np.median(strengths) * .1])
    offsets = points[:, 1]
    return {"a": row["a"], "b": row["b"], "approved": not plan["RequiresReview"],
            "tempo": tempo, "seconds": length, "attacks": len(points),
            "medianMs": float(np.median(offsets)),
            "p95AbsoluteMs": float(np.percentile(np.abs(offsets), 95)),
            "firstQuarterMs": float(np.median(offsets[:max(1, len(offsets) // 4)])),
            "lastQuarterMs": float(np.median(offsets[-max(1, len(offsets) // 4):]))}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("results")
    parser.add_argument("ffmpeg")
    parser.add_argument("report")
    parser.add_argument("--rubberband")
    parser.add_argument("--band", choices=["low", "full"], default="low")
    args = parser.parse_args()
    RUBBERBAND = args.rubberband
    BAND = args.band
    with Path(args.report).open("w", encoding="utf-8") as output:
        for line in Path(args.results).read_text(encoding="utf-8-sig").splitlines():
            row = json.loads(line)
            if "plan" not in row:
                continue
            result = audit(row, args.ffmpeg)
            text = json.dumps(result, ensure_ascii=True)
            print(text, flush=True)
            output.write(text + "\n")
            output.flush()
