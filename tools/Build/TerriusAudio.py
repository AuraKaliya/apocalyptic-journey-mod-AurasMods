"""Cut the original, recorded game cues into bounded 24 kHz mono PCM for Unity."""
import json
import sys
import wave
from array import array
from pathlib import Path

root = Path(__file__).resolve().parents[2] / 'src/resource/Terrias'
source = root / 'GUI/Masters/Travel/Sound'
target = root / 'audio/Terrius'
spec = json.loads((source/'Sources.json').read_text(encoding='utf-8'))
rate = 24000

def convert(row):
    name, index, start, end, peak = row
    with wave.open(str(source/spec['source'][index]['file'])) as f:
        assert f.getsampwidth() == 2 and f.getframerate() == rate*2 and f.getnchannels()==2
        f.setpos(round(start*rate)*2)
        frames = array('h', f.readframes(round((end-start)*rate)*2))
    if sys.byteorder != 'little':
        frames.byteswap()
    # Decimate with a low-pass kernel and downmix.
    mono = [(l+r)/2 for l,r in zip(frames[::2],frames[1::2])]
    from math import pi, sin, cos
    kernel = [(sin(.44*pi*i)/(pi*i) if i else .44)*(.5+.5*cos(pi*i/16)) for i in range(-16,17)]
    padded = [0]*16+mono+[0]*16
    values = [sum(a*b for a,b in zip(kernel,padded[i:i+33])) for i in range(0,len(mono),2)]
    if name == 'Wind':
        # Equal power wrap. A loop joins in the continuous middle of the original ambience.
        n = rate
        cross = [a*cos(i*pi/(2*n))+b*sin(i*pi/(2*n)) for i,(a,b) in enumerate(zip(values[-n:],values[:n]))]
        values = values[n:-n]+cross
    else:
        for i in range(round(rate*.04)):
            values[i] *= min(1,i/(rate*.006))
            values[-1-i] *= i/(rate*.04)
    gain = 32767*10**(peak/20)/max(map(abs,values))
    data = array('h',(round(x*gain) for x in values))
    if sys.byteorder != 'little':
        data.byteswap()
    with wave.open(str(target/(name+'.wav')),'wb') as out:
        out.setparams((1,2,rate,0,'NONE','not compressed'))
        out.writeframes(data.tobytes())

if __name__ == '__main__':
    target.mkdir(parents=True, exist_ok=True)
    for cue in spec['cuts']:
        convert(cue)
