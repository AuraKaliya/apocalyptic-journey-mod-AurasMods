"""Local Wan motion study. It never writes into a content pack or starts a web server."""
import argparse
import json
import subprocess
import sys
import time
from pathlib import Path

root = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument("--comfy", type=Path, default=Path("D:/ThirdLibrary/ComfyUI/v0.49.0"))
parser.add_argument("--weights", type=Path, default=Path("D:/ThirdLibrary/Wan/2.2-TI2V-5B"))
parser.add_argument("--ffmpeg", default="D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe")
args = parser.parse_args()
source = root / "src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Eclipse.png"
work = root / "build/Cinematics"
out = root / "build/reports/SkillCinematics"
out.mkdir(exist_ok=True, parents=True)
sys.path.insert(0, str(args.comfy.resolve(strict=True)))
sys.argv = [__file__, "--base-directory", str(work), "--disable-all-custom-nodes",
            "--preview-method", "none", "--disable-smart-memory", "--reserve-vram", "1.5"]
import comfy.options
comfy.options.enable_args_parsing()
import folder_paths
import nodes
from comfy_extras.nodes_model_advanced import ModelSamplingSD3
from comfy_extras.nodes_wan import Wan22ImageToVideoLatent
import comfy.model_management as memory
import torch

for directory in ("diffusion_models", "text_encoders", "vae"):
    folder_paths.add_model_folder_path(directory, str(args.weights / directory), is_default=True)
w, h, frames, steps, seed = 640, 352, 33, 16, 31779
positive = ("Locked wide shot. A motionless black eclipsed sun hangs between perfectly still "
            "cathedral arches. Scarlet clouds roll slowly clockwise around its golden rim. "
            "Tiny orange sparks drift upwards, beautifully detailed painted fantasy sky.")
negative = "camera movement, zoom, shake, sun moving, melting architecture, flicker, letters, person, logo, oversaturation"
started = time.monotonic()
with torch.inference_mode():
    torch.cuda.reset_peak_memory_stats()
    clip = nodes.CLIPLoader().load_clip("umt5_xxl_fp8_e4m3fn_scaled.safetensors", "wan")[0]
    prompts = [nodes.CLIPTextEncode().encode(clip, p)[0] for p in (positive, negative)]
    del clip
    memory.unload_all_models()
    memory.soft_empty_cache()
    vae = nodes.VAELoader().load_vae("wan2.2_vae.safetensors")[0]
    folder_paths.set_input_directory(str(source.parent))
    start = nodes.LoadImage().load_image(source.name)[0]
    latent = Wan22ImageToVideoLatent.execute(vae, w, h, frames, 1, start)[0]
    unet = nodes.UNETLoader().load_unet("wan2.2_ti2v_5B_fp16.safetensors", "default")[0]
    model = ModelSamplingSD3().patch(unet, 5.0)[0]
    sample = nodes.common_ksampler(model, seed, steps, 5.0, "uni_pc", "simple", *prompts, latent)[0]
    memory.unload_all_models()
    memory.soft_empty_cache()
    film = nodes.VAEDecode().decode(vae, sample)[0]
    if not torch.isfinite(film).all() or tuple(film.shape) != (frames, h, w, 3):
        raise ValueError("Invalid generated frame sequence")
    elapsed = round(time.monotonic() - started, 2)
    pixels = film.mul(255).round().clamp(0, 255).byte().cpu().numpy()
    subprocess.run([args.ffmpeg, "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "rgb24",
                    "-s", f"{w}x{h}", "-r", "24", "-i", "-", "-c:v", "libx264", "-crf", "14",
                    "-pix_fmt", "yuv420p", str(out / "WanEclipse.mp4")], input=pixels.tobytes(), check=True)
    report = dict(gpu=torch.cuda.get_device_name(), torch=torch.__version__, seed=seed,
                  steps=steps, positive=positive, negative=negative, frames=frames,
                  size=[w,h], seconds=elapsed, peakMiB=round(torch.cuda.max_memory_allocated()/2**20),
                  frameDelta=float((film[1:]-film[:-1]).abs().mean()))
    (out / "Video.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(report)
