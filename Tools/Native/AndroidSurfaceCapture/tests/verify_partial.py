"""Verify a retained Surface recording after deliberately rejecting a late hardware PTS."""
import argparse
import json
from pathlib import Path
import re
import subprocess


def verify(log, video):
    session = log.read_text(encoding="utf-8", errors="replace").rsplit("[AndroidSurfaceCapture]Ready ", 1)
    if len(session) != 2:
        raise SystemExit("Expected a confirmed Surface recording")
    take = session[1].split("Scene loaded: Game", 1)[0]
    failures = re.findall(r"\[MajSurface\]Failure code=(-?\d+) stage=.*? detail=(-?\d+)", take)
    if len(failures) != 1 or failures[0][0] != "-32":
        raise SystemExit("Expected a single hardware timestamp fault after confirmation")
    packets = int(failures[0][1])
    if packets <= 0 or take.count("Recording finalization failed:") != 1 or "Trying MediaCodec" in take:
        raise SystemExit("The failed take must stop once without switching transport")
    info = subprocess.check_output([
        "ffprobe", "-v", "error", "-select_streams", "v:0", "-count_packets", "-count_frames",
        "-show_entries", "stream=nb_read_packets,nb_read_frames", "-of", "json", video,
    ], text=True)
    streams = json.loads(info)["streams"]
    if len(streams) != 1 or any(streams[0].get(key) != str(packets)
                                for key in ("nb_read_packets", "nb_read_frames")):
        raise SystemExit(f"Expected {packets} decodable frames preceding the rejected timestamp")
    subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-i", video,
                    "-map", "0:v:0", "-f", "null", "-"], check=True)
    if f"[MajSurface]Finalized partial video packets={packets}\n" not in take:
        raise SystemExit("Missing partial trailer diagnostic")
    print(f"Decoded all {packets} accepted packets and preserved error -32")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path)
    parser.add_argument("video", type=Path)
    args = parser.parse_args()
    try:
        verify(args.log, args.video)
    except subprocess.CalledProcessError as error:
        raise SystemExit(f"{error.cmd[0]} could not read the retained video") from error
