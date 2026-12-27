import io.github.psd2live.document.*
import io.github.psd2live.document.art.*
import io.github.psd2live.project.*
import io.github.psd2live.history.WorkspaceHistoryTree
import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.core.AuthoredRig
import io.github.psd2live.core.RigCheckpoint
import io.github.psd2live.core.SkeletonRig
import io.github.psd2live.rig.model.*
import io.github.psd2live.algorithms.motion.*
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.*
import java.nio.file.*
import java.io.*
import java.awt.image.BufferedImage
import javax.imageio.ImageIO
import kotlin.math.*
import io.github.psd2live.format.model.Floats
import io.github.psd2live.format.model.VertexGroup as Group
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.core.RigPreviewModel
import io.github.psd2live.format.compile.FrameSpec
import java.awt.RenderingHints
import io.github.psd2live.document.Side

internal val root=Path.of("").toAbsolutePath()
internal val scratch=root.resolve("build/psd2live-sdk-staging")
internal val output=root.resolve("model")
internal data class Plate(val id:String,val x:Int,val y:Int,val w:Int,val h:Int,val rgba:ByteArray)
internal fun art(plates:List<Plate>,w:Int,h:Int): WorkspaceSourceArt {
   val layers=plates.reversed().mapIndexed { i,p->WorkspaceSourceLayer(LayerId(p.id),p.id,"",SourceLayerKind.Raster,true,
       i,LayerBounds(p.x,p.y,p.w,p.h),1f,false,LayerBlend.Normal,ChannelMask.ALL,LayerRaster(p.w,p.h,p.rgba),null,null,false)}
   return WorkspaceSourceArt(w,h,layers,emptyList())
}
internal fun setup(mesh:Boolean)=PipelineConfig(meshOnly=mesh,generateDeformers=!mesh,generatePhysics=false,motionBasic=false,
    motionIdle=false,motionBlink=false,motionNod=false,motionShake=false,motionSkeleton=false,exportMotions=true,
    meshSpacing=13,meshInteriorDensity=18f,alphaThreshold=2,seeThroughBrows=false,seeThroughEyes=false)
internal fun base(a:WorkspaceSourceArt)=WorkspaceDocument(a,emptyMap(),emptySet(),emptyMap(),emptyMap(),RigEditOverlay.Empty,
       settings=WorkspaceSettingsCodec.encode(setup(true)))

// The local rotation of every joint is relative to its parent's posed heading.
internal fun group(ids:List<Parameter>)=ids.map{ParameterNode.Param(it.id)}
internal fun axis(id:String,vararg v:Float)=KeyformAxis(ParameterId(id),v)
internal val axis3=floatArrayOf(-1f,0f,1f)
internal fun motionAxis(id:String,x:Float,y:Float,dx:Float,dy:Float)=Deformer.Rotation(
    id=DeformerId("D"+id),name=id,parent=null,partId=null,baseAngle=0f,
    geometryGrid=KeyformGrid(listOf(axis("Param"+id,*axis3)),axis3.mapIndexed{i,v->
       KeyformCell(intArrayOf(i),RotationPivotForm(x+v*dx,y+v*dy,0f,1f))}))
internal fun ctrl(id:String,name:String,lo:Float=-1f,hi:Float=1f,neutral:Float=0f)=Parameter(ParameterId(id),name,lo,hi,neutral)
internal fun curve(id:String,samples:List<Float>,step:Int=4):MotionCurve {
 val keys=(0..frames step step).map{MotionKey(it/60f,samples[it],MotionInterpolation.LINEAR)}
 return MotionCurve(id, keys.filterIndexed{i,k->i==0||i==keys.lastIndex||k.value!=keys[i-1].value||k.value!=keys[i+1].value})
}
internal fun png(img:BufferedImage,path:Path){ImageIO.write(img,"png",path.toFile())}
internal fun bitmap(p:Plate):BufferedImage{
    val img=BufferedImage(p.w,p.h,BufferedImage.TYPE_INT_ARGB)
    val px=IntArray(p.w*p.h)
    fun ch(i:Int)=p.rgba[i].toInt() and 255
    for(i in px.indices)px[i]=(ch(4*i+3) shl 24) or (ch(4*i) shl 16) or (ch(4*i+1) shl 8) or ch(4*i+2)
    img.setRGB(0,0,p.w,p.h,px,0,p.w)
    return img
}


internal fun thumb(pre:RigPreviewModel):ByteArray{
    val ir=RigIrCompiler.compile(pre)
    val spec=FrameSpec.canvas(ir,480)
    val render=IrFrameRenderer.open(ir,false)
    val r=render.render(emptyMap(),0f,spec,null)
    val img=BufferedImage(r.width,r.height,BufferedImage.TYPE_INT_ARGB)
    img.setRGB(0,0,r.width,r.height,r.argb,0,r.width)
    render.close()
    return ByteArrayOutputStream().also{ImageIO.write(img,"png",it)}.toByteArray()
}

internal fun regular(p:Plate,orig:DrawableMesh,nx:Int,ny:Int):DrawableMesh{
    val count=(nx+1)*(ny+1)
    val pos=FloatArray(count*2)
    val uv=FloatArray(count*2)
    val ix=IntArray(6*nx*ny)
    val old=orig.positions
    val src=orig.uvs
    fun slope(axis:Int):Float{
        val idx=(axis until old.size step 2).maxBy{abs(old[it]-old[axis])}
        return (src[idx]-src[axis])/(old[idx]-old[axis])
    }
    val sx=slope(0);val sy=slope(1)
    check(sx.isFinite() && sy.isFinite() && sx>0 && sy>0)
    for(j in 0..ny)for(i in 0..nx){
        val k=j*(nx+1)+i
        pos[2*k]=p.x+i*p.w.toFloat()/nx
        pos[2*k+1]=p.y+j*p.h.toFloat()/ny
        uv[2*k]=src[0]+(pos[2*k]-old[0])*sx
        uv[2*k+1]=src[1]+(pos[2*k+1]-old[1])*sy
        if(j<ny&&i<nx){
            val a=k+nx+1
            intArrayOf(k,a,k+1,k+1,a,a+1).copyInto(ix,(j*nx+i)*6)
        }
    }
    return DrawableMesh(pos,uv,ix)
}
