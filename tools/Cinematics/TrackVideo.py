"""Track a single repair region in a 24 fps review clip. The result is a mask, never a replacement shot."""
import argparse
import json
from pathlib import Path
import subprocess
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from H3Assets import HOME, REPORT, acquire, digest, preserve
from H3Workflows import FFMPEG, save


def inspect_video(path):
    info = json.loads(subprocess.check_output([str(Path(FFMPEG).with_name("ffprobe.exe")), "-v", "error",
        "-select_streams", "v:0", "-show_entries", "stream=width,height,r_frame_rate,avg_frame_rate,nb_frames",
        "-of", "json", str(path)]))["streams"][0]
    if info["r_frame_rate"] != "24/1" or info["avg_frame_rate"] != "24/1":
        raise ValueError("Normalize the reference to constant 24 fps before tracking")
    return info["width"], info["height"], int(info["nb_frames"])


def validate_source(source, count, label):
    if source.resolve().is_relative_to((HOME/"temp").resolve()):
        raise ValueError("Save this temporary preview outside ComfyUI/temp before tracking")
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9]{0,31}", label):
        raise ValueError("Use a short alphanumeric tracking label")
    if label.casefold()=="eclipse" and (label!="Eclipse" or count!=22 or
            source.resolve()!=(REPORT/"Eclipse.mp4").resolve()):
        raise ValueError("Eclipse is reserved for 22 frames of the reference clip. Choose a different --label.")


def track(source, weights, points, count, label):
    validate_source(source, count, label)
    source_hash = digest(source)
    import numpy as np
    import torch
    w, h, frames = inspect_video(source)
    if min(w,h)<256 or w%32 or h%32:
        raise ValueError("Prepare 32-pixel multiples with at least 256 pixels per side before marking points")
    from transformers import Sam2ImageProcessor, Sam2VideoProcessor, Sam2VideoVideoProcessor, Sam2VideoModel
    count = frames if count is None else count
    if count % 17 != 5 or count > min(362, frames) or count < 5:
        raise ValueError("Select a valid H3 span of 5, 22, 39, 56, 73 ... frames")
    if (not any(t == 1 for _, _, t in points) or
            any(not (0 <= x < w and 0 <= y < h and t in (0, 1)) for x, y, t in points)):
        raise ValueError("Expected in-frame foreground (1) and optional background (0) points")
    folder = HOME / "input"
    folder.mkdir(exist_ok=True, parents=True)
    temp = HOME / "tracking" / label
    temp.mkdir(exist_ok=True, parents=True)
    (REPORT / "Studio").mkdir(exist_ok=True, parents=True)
    clip = temp / "Tracking.mp4"
    mask = temp / "Region.mp4"
    if source.resolve() in (clip.resolve(),mask.resolve()):
        raise ValueError("Select a source outside the tracking scratch files")
    run = [FFMPEG, "-nostdin", "-y", "-loglevel", "error"]
    subprocess.run([*run, "-i", str(source), "-map", "0:v:0", "-frames:v", str(count), "-an",
                    "-c:v", "libx264", "-crf", "12", "-pix_fmt", "yuv420p", str(clip)], check=True)
    raw = subprocess.check_output([*run, "-i", str(clip), "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
    video = np.frombuffer(raw, dtype=np.uint8).reshape(count, h, w, 3).copy()
    device = "cuda" if torch.cuda.is_available() else "cpu"
    processor = Sam2VideoProcessor(Sam2ImageProcessor.from_pretrained(weights, local_files_only=True),
                                   Sam2VideoVideoProcessor())
    model = Sam2VideoModel.from_pretrained(weights, local_files_only=True).to(device).eval()
    masks, ratios, overlap = [], [], []
    with torch.inference_mode():
        session = processor.init_video_session(video=video, inference_device=device, video_storage_device="cpu")
        processor.add_inputs_to_inference_session(inference_session=session, frame_idx=0, obj_ids=1,
            input_points=[[[[x,y] for x,y,_ in points]]], input_labels=[[[t for _,_,t in points]]])
        for frame in model.propagate_in_video_iterator(session, start_frame_idx=0):
            if frame.frame_idx != len(masks):
                raise RuntimeError("Nonconsecutive SAM 2 results")
            region = processor.post_process_masks([frame.pred_masks.cpu()], [(h, w)])[0].numpy().reshape(h, w) > 0
            ratios.append(round(float(region.mean()), 6))
            if masks:
                overlap.append(round(float((masks[-1] & region).sum() / max((masks[-1] | region).sum(), 1)), 5))
            masks.append(region)
    if len(masks) != count or min(ratios) <= 0 or max(ratios) >= 1:
        raise ValueError("Tracking lost the subject or selected the entire image. Correct hints or split shot.")
    subprocess.run([*run, "-f", "rawvideo", "-pix_fmt", "gray", "-s", f"{w}x{h}", "-r", "24", "-i", "-",
        "-an", "-c:v", "libx264", "-crf", "0", "-pix_fmt", "yuv420p", str(mask)],
        input=(np.stack(masks).astype(np.uint8)*255).tobytes(), check=True)
    files = {}
    for key, path in (("video", clip), ("mask", mask)):
        if inspect_video(path) != (w,h,count):
            raise ValueError("Mask and reference must remain synchronized")
        file = preserve(folder / (label + "-" + key + ".mp4"), path.read_bytes())
        files[key] = dict(file=file.name, sha256=digest(file))
    if digest(source)!=source_hash:
        raise ValueError("Reference changed while tracking")
    report = dict(files=files, source=source_hash, original=str(source.resolve()), weights=digest(weights / "model.safetensors"),
                  points=points, size=[w,h], fps=24, frames=count, area=ratios, adjacentIoU=overlap,
                  review="Check outline, occlusion and attachments by hand. White means replace.")
    save(REPORT / "Studio" / (label+".track.json"), report)
    print(device, count, files, "area", min(ratios), max(ratios), "minimum adjacent IoU", min(overlap))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=REPORT / "Eclipse.mp4")
    parser.add_argument("--weights", type=Path, default=Path("D:/ThirdLibrary/SAM2.1/HieraTiny-de431c"))
    parser.add_argument("--point", type=int, nargs=3, action="append", metavar=("X","Y","LABEL"))
    parser.add_argument("--frames", type=int)
    parser.add_argument("--label", default="Eclipse")
    args = parser.parse_args()
    if args.frames is None and args.label=="Eclipse":
        args.frames=22
    if not args.point and args.source != REPORT / "Eclipse.mp4":
        parser.error("Provide --point X Y 1 for a different clip")
    with acquire():
        track(args.source, args.weights, args.point or [(255,132,1),(150,130,0),(365,130,0)],
              args.frames, args.label)
