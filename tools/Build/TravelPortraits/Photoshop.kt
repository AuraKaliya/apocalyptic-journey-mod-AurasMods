import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.RigPreviewModel
import io.github.psd2live.document.art.SourceArt
import io.github.psd2live.format.eval.IrDeformationEvaluator
import io.github.psd2live.project.ProjectRepository
import io.github.psd2live.rig.model.BlendMode
import java.awt.image.BufferedImage
import java.io.ByteArrayOutputStream
import java.io.DataOutputStream
import java.nio.file.Files
import java.nio.file.Path
import javax.imageio.ImageIO
import kotlin.math.*
import kotlinx.coroutines.runBlocking

// This project uses an ungrouped, 8-bit RGB stack. Photoshop stores its layer records BACK to
// FRONT. The PSD2Live source list is the reverse. Never change the rig list to fix a PSD.
internal object Photoshop {
    private data class Sheet(val plate:Plate,val alpha:Int,val screen:Boolean,val visible:Boolean,
                             val mask:Plate?,val clip:Boolean,val invert:Boolean) {
        fun coverage(x:Int,y:Int):Int {
            val m=mask?:return 255
            val a=x-m.x;val b=y-m.y
            val v=if(a in 0 until m.w && b in 0 until m.h) m.rgba[(b*m.w+a)*4+3].toInt() and 255 else 0
            return if(invert)255-v else v
        }
    }
    private fun stack(art:SourceArt,pre:RigPreviewModel):List<Sheet>{
        check(art.groups.isEmpty()){"This writer only supports the ungrouped stack"}
        val rig=pre.rig
        val map=rig.layerIdByDrawableId
        val draw=rig.puppet.drawables.associateBy{map.getValue(it.id.raw)}
        val defaults=IrDeformationEvaluator.evaluate(RigIrCompiler.compile(pre),emptyMap())
        val source=art.layers.sortedByDescending{it.order}
        val plates=source.associate{l->
            val b=l.bounds;val tex=checkNotNull(l.raster)
            check(tex.width==b.width&&tex.height==b.height&&l.name==l.id.raw)
            l.name to Plate(l.name,b.left,b.top,b.width,b.height,tex.rgba)
        }
        check(plates.size==source.size&&draw.keys==plates.keys)
        return source.mapIndexed{i,l->
            val m=draw.getValue(l.name)
            val opacity=defaults.opacity.getValue(m.id.raw)
            check(m.maskedBy.size<=1)
            val mask=m.maskedBy.firstOrNull()?.let{plates.getValue(map.getValue(it.raw))}
            // Use a live Photoshop clipping relationship on adjacent eye white/iris.
            // Non-adjacent masks (e.g. crossing shadow) get a separate editable user mask.
            val clip=mask!=null&&!m.invertMask&&i>0&&source[i-1].name==mask.id&&l.name.startsWith("EyeIris")
            Sheet(plates.getValue(l.name),(opacity*255).roundToInt().coerceIn(0,255),
                m.blendMode==BlendMode.Screen,l.visible,mask,clip,m.invertMask)
        }
    }
    private fun bytes(write:DataOutputStream.()->Unit):ByteArray{
        val buf=ByteArrayOutputStream()
        DataOutputStream(buf).use{it.write()}
        return buf.toByteArray()
    }
    // Each PSD scan line is an independent PackBits stream. For RGB and alpha the
    // merged image has one shared row table. Individual layer channels have their own.
    private fun pack(out:ByteArrayOutputStream,r:ByteArray){
        var i=0
        fun repeatAt(k:Int)=k+2<r.size&&r[k]==r[k+1]&&r[k]==r[k+2]
        while(i<r.size){
            val start=i++
            if(repeatAt(start)){
                while(i<r.size&&i-start<128&&r[i]==r[start])i++
                out.write(257-(i-start));out.write(r[start].toInt())
            }else{
                while(i<r.size&&i-start<128&&!repeatAt(i))i++
                out.write(i-start-1);out.write(r,start,i-start)
            }
        }
    }
    private fun rle(w:Int,h:Int,n:Int=1,row:(Int,Int,ByteArray)->Unit):ByteArray=bytes{
        writeShort(1)
        val data=ByteArrayOutputStream();val line=ByteArray(w)
        for(c in 0 until n)for(y in 0 until h){
            row(c,y,line)
            val start=data.size();pack(data,line)
            val size=data.size()-start
            check(size<=65535);writeShort(size)
        }
        data.writeTo(this)
    }
    private fun DataOutputStream.rect(p:Plate){
        writeInt(p.y);writeInt(p.x);writeInt(p.y+p.h);writeInt(p.x+p.w)
    }
    private fun DataOutputStream.rec(s:Sheet,id:Int,payload:ByteArrayOutputStream){
        val p=s.plate
        val userMask=s.mask!=null&&!s.clip
        rect(p)
        val channels=if(userMask)intArrayOf(-1,0,1,2,-2)else intArrayOf(-1,0,1,2)
        writeShort(channels.size)
        for(ch in channels){
            val data=rle(p.w,p.h){_,y,row->
                if(ch==-2)for(x in row.indices)row[x]=s.coverage(x+p.x,y+p.y).toByte()
                else{
                    var k=y*p.w*4+(if(ch<0)3 else ch)
                    for(x in row.indices){row[x]=p.rgba[k];k+=4}
                }
            }
            writeShort(ch);writeInt(data.size);payload.write(data)
        }
        writeBytes("8BIM");writeBytes(if(s.screen)"scrn" else "norm")
        writeByte(s.alpha);writeByte(if(s.clip)1 else 0);writeByte(if(s.visible)0 else 2);writeByte(0)
        val extra=bytes{
            if(userMask){
                writeInt(20);rect(p);writeByte(if(s.invert)255 else 0);writeByte(0);writeShort(0)
            }else writeInt(0)
            writeInt(0)
            check(p.id.length in 1..255&&p.id.all{it.code in 32..126})
            writeByte(p.id.length);writeBytes(p.id);repeat((3-p.id.length)and 3){writeByte(0)}
            writeBytes("8BIMluni");writeInt(4+p.id.length*2);writeInt(p.id.length);writeChars(p.id)
            writeBytes("8BIMlyid");writeInt(4);writeInt(id)
        }
        writeInt(extra.size);write(extra)
    }
    private fun composite(layers:List<Sheet>,w:Int,h:Int,proof:Path?):ByteArray{
        val out=Array(4){FloatArray(w*h)}
        for(s in layers){
            if(!s.visible||s.alpha==0)continue
            val p=s.plate
            for(y in max(p.y,0) until min(h,p.y+p.h))for(x in max(p.x,0) until min(w,p.x+p.w)){
                val off=((y-p.y)*p.w+x-p.x)*4
                val a=(p.rgba[off+3].toInt()and 255)
                if(a==0)continue
                val k=y*w+x
                val sa=a/255f*(s.alpha/255f)*s.coverage(x,y)/255f
                for(c in 0..2){
                    val v=(p.rgba[off+c].toInt()and 255)/255f
                    val prev=out[c][k]
                    out[c][k]=if(s.screen)prev+sa*v*(1f-prev)else sa*v+prev*(1f-sa)
                }
                out[3][k]+=sa*(1f-out[3][k])
            }
        }
        fun q(f:Float)=round(f*255).toInt().coerceIn(0,255)
        if(proof!=null){
            val img=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB)
            val pixels=IntArray(w*h){i->
                val a=out[3][i]
                if(a<=0f)0 else (q(a) shl 24)or(q(out[0][i]/a) shl 16)or(q(out[1][i]/a) shl 8)or q(out[2][i]/a)
            }
            img.setRGB(0,0,w,h,pixels,0,w);ImageIO.write(img,"png",proof.toFile())
        }
        // A negative layer count declares merged transparency. Matte the merged
        // colour planes on white per PSD convention. Editable layers are straight RGBA.
        return rle(w,h,4){c,y,line->
            for(x in line.indices){
                val i=y*w+x
                line[x]=q(if(c==3)out[3][i] else out[c][i]+1f-out[3][i]).toByte()
            }
        }
    }
    fun encode(art:SourceArt,pre:RigPreviewModel,proof:Path?=null):ByteArray{
        val w=art.widthPx;val h=art.heightPx;val layers=stack(art,pre)
        val block=bytes{
            writeShort(-layers.size)
            val data=ByteArrayOutputStream()
            layers.forEachIndexed{i,s->rec(s,i+1,data)}
            data.writeTo(this)
            if(size()%2!=0)writeByte(0)
        }
        return bytes{
            writeBytes("8BPS");writeShort(1);write(ByteArray(6));writeShort(4)
            writeInt(h);writeInt(w);writeShort(8);writeShort(3)
            writeInt(0);writeInt(0)
            writeInt(block.size+8);writeInt(block.size);write(block);writeInt(0)
            write(composite(layers,w,h,proof))
        }
    }
}
