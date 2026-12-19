"""Offline mask benchmark on already labelled project sources. No model downloads or artwork writes."""
from argparse import ArgumentParser
from pathlib import Path
import json
import numpy as np
from PIL import Image
import torch
from transformers import Sam2Processor, Sam2Model

root=Path(__file__).resolve().parents[2]
parser=ArgumentParser()
parser.add_argument('weights',type=Path)
reportPath=root/'build/reports/SkillCinematics/Segmentation.json'
args=parser.parse_args()
device="cuda" if torch.cuda.is_available() else "cpu"
processor=Sam2Processor.from_pretrained(args.weights,local_files_only=True)
model=Sam2Model.from_pretrained(args.weights,local_files_only=True).to(device).eval()
# Foreground hints only. Alpha is withheld from the predictor, used for scoring.
tests=[
  ("DivineSelection","AuraTools/Resources/Media/Scenes/Roles/1/skill_cg.png",[[529,489],[512,265],[539,1168],[786,788]]),
  ("RoyalDecree","AuraTools/Resources/Media/Scenes/Roles/_3/skill_cg.png",[[788,361],[899,831],[156,676],[1347,260]]),
  ("MorningStar","Terrias/Resources/Media/Scenes/Loneermorningstarprayer.png",[[827,474],[822,721],[683,283],[399,751]])]
report={"hardware":torch.cuda.get_device_name(0) if device=="cuda" else device,"torch":torch.__version__,"samples":[]}
with torch.inference_mode():
    for name,path,hints in tests:
        image=np.array(Image.open(root/'src/resource'/path).convert('RGBA'))
        gt=image[:,:,3]>=128
        # Sample RGB as a flattened neutral-background input. No alpha fed to SAM.
        a=image[:,:,3:4].astype('float32')/255
        rgb=(image[:,:,:3]*a+np.array([22,21,45])*(1-a)).astype('uint8')
        inputs=processor(images=rgb,input_points=[[hints]],input_labels=[[[1]*len(hints)]],return_tensors='pt').to(device)
        outputs=model(**inputs)
        masks=processor.post_process_masks(outputs.pred_masks.cpu(),inputs['original_sizes'].cpu())[0][0].numpy()>0
        scores=outputs.iou_scores[0,0].float().cpu().numpy()
        selected=masks[int(np.argmax(scores))]
        recall=lambda region:round(float((selected&region).sum()/max(1,region.sum())),4)
        edge=(image[:,:,3]>8)&(image[:,:,3]<247)
        report["samples"].append({"subject":name,"points":hints,"IoU":round(float((selected & gt).sum()/(selected|gt).sum()),4),
                                  "foregroundRecall":recall(gt),"softEdgeCoverage":recall(edge),
                                  "candidates":len(masks)})
if device=="cuda":
    report['peakMiB']=int(torch.cuda.max_memory_allocated()/1048576)
result=json.dumps(report,indent=2)
reportPath.parent.mkdir(parents=True,exist_ok=True)
reportPath.write_text(result+"\n",encoding="utf8")
print(result)
