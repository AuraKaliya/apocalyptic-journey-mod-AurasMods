import io.github.psd2live.core.*
import io.github.psd2live.project.ProjectRepository
import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.format.compile.FrameSpec
import java.nio.file.*
import javax.imageio.ImageIO
import java.util.zip.ZipFile
import java.security.MessageDigest

// One footprint for the entire set. Four-by-four box sampling in associated
// alpha keeps fine dark outlines intact even at the edge of a translucent glow.
internal fun sprite(raw:IntArray):IntArray {
    require(raw.size==1024*1024)
    val pixels=IntArray(384*384)
    for(y in 0 until 256)for(x in 0 until 256){
        var a=0;var r=0;var g=0;var b=0
        for(dy in 0..3)for(dx in 0..3){
            val p=raw[(4*y+dy)*1024+4*x+dx]
            val t=p ushr 24
            a+=t;r+=t*(p ushr 16 and 255);g+=t*(p ushr 8 and 255);b+=t*(p and 255)
        }
        if(a<8)continue
        fun channel(v:Int)=(v+a/2)/a
        pixels[(y+64)*384+64+x]=((a+8)/16 shl 24) or (channel(r) shl 16) or (channel(g) shl 8) or channel(b)
    }
    return pixels
}

internal fun Studio.saveOrCompare(pixels:IntArray,w:Int,path:String){
    val file=dest.resolve(path)
    if(task=="Verify"){
        val im=ImageIO.read(file.toFile())
        check(im.width==w&&im.height==w&&pixels.contentEquals(im.getRGB(0,0,w,w,null,0,w))){"Render changed: $file"}
    }else png(image(pixels,w,w),file)
}

internal fun Studio.checkEmbedded(){
    ZipFile(model.toFile()).use{zip->
        val hash=zip.getInputStream(zip.getEntry("source/original.psd")).use{
            MessageDigest.getInstance("SHA-256").digest(it.readBytes()).joinToString(""){byte->"%02x".format(byte)}
        }
        check(hash==plan.string("psdHash")){"Embedded PSD differs from P02"}
    }
}

internal val camera=FrameSpec(0f,0f,1024f,1024f,1024,1024,0)
internal suspend fun Studio.checkIdle(){
    ProjectRepository(writeHeadCache=false).open(source).use{repo->
        val doc=repo.history.head().snapshot
        val ir=RigIrCompiler.compile(WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc))
        val draw=IrFrameRenderer.open(ir,false)
        try{
            val idle=shots.single{it.loop}
            val clip=doc.rigEdits.motionClips.single{it.name==idle.clip}
            repeat(idle.count){i->
                val values=MotionClips.sampleAll(clip,i*idle.step/rate.toDouble()).mapKeys{it.key.raw}
                val pixels=draw.render(values,0f,camera,null).argb
                val file=dest.resolve("raw/Idle/$i.png")
                val actual=ImageIO.read(file.toFile()).getRGB(0,0,1024,1024,null,0,1024)
                check(pixels.contentEquals(actual)){"P02 diverged at frame $i: "+pixels.indices.count{pixels[it]!=actual[it]}+" pixels"}
            }
            println("Idle: all ${idle.count} frames match the unmodified P02 rig.")
        }finally{draw.close()}
    }
}
