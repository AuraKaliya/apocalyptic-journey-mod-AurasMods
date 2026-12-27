import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.project.ProjectRepository
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.format.compile.FrameSpec
import java.awt.RenderingHints
import java.awt.image.BufferedImage
import java.nio.file.Files
import java.nio.file.Path
import javax.imageio.ImageIO
import kotlin.math.*

// Runtime sprite import. The original models, poses and shared native image files are read-only.
private suspend fun sample(project:Path,clipName:String,count:Int,consume:(Int,BufferedImage)->Unit){
    ProjectRepository(writeHeadCache=false).open(project).use { repo ->
        val doc=repo.history.head().snapshot
        val clip=doc.rigEdits.motionClips.single{it.name==clipName}
        require(clip.loop && (count==1 || clip.duration.toDouble()==6.0))
        val ir=RigIrCompiler.compile(WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc))
        val w=ir.canvas.width.toInt()
        val h=ir.canvas.height.toInt()
        val spec=FrameSpec(0f,0f,ir.canvas.width,ir.canvas.height,w,h)
        val renderer=IrFrameRenderer.open(ir,false)
        try {
            repeat(count) { i ->
                val pose=MotionClips.sampleAll(clip,i/12.0).mapKeys{it.key.raw}
                val argb=renderer.render(pose,0f,spec,null).argb
                val frame=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB)
                frame.setRGB(0,0,w,h,argb,0,w)
                consume(i,frame)
            }
        } finally { renderer.close() }
    }
}

// Keep the P02 idle origin. Center the larger pose masters at one scale and
// register the bottom of the supporting boot to the idle ground line (row 312).
private fun sprite(frame:BufferedImage,soleY:Int?=null):BufferedImage {
    val size=if(soleY==null)1024 else 1254
    require(frame.width==size && frame.height==size && frame.colorModel.hasAlpha())
    val step=if(soleY==null)4 else 5
    val area=step*step
    val minAlpha=if(soleY==null)1 else 3 // suppress stray near-transparent pixels in the pose masters
    val left=(384*step-size)/2
    val top=if(soleY==null)64*step else 313*step-(soleY+1)
    require(top>=0 && top+size<=384*step)
    val raw=frame.getRGB(0,0,size,size,null,0,size)
    val out=BufferedImage(384,384,BufferedImage.TYPE_INT_ARGB)
    val rows=top/step..(top+size-1)/step
    val columns=left/step..(left+size-1)/step
    for(y in rows)for(x in columns){
        val sx=x*step-left
        val sy=y*step-top
        var a=0;var r=0;var g=0;var b=0
        for(j in max(0,sy) until min(size,sy+step))for(i in max(0,sx) until min(size,sx+step)){
            val p=raw[j*size+i]
            val t=p ushr 24
            a+=t;r+=t*(p ushr 16 and 255);g+=t*(p ushr 8 and 255);b+=t*(p and 255)
        }
        val alpha=(a+area/2)/area
        if(alpha<minAlpha)continue
        fun channel(v:Int)=(v+a/2)/a
        out.setRGB(x,y,(alpha shl 24) or (channel(r) shl 16) or (channel(g) shl 8) or channel(b))
    }
    return out
}

private fun face(source:BufferedImage,template:BufferedImage,choice:Boolean):BufferedImage {
    val n=if(choice)192 else 84
    check(template.width==n && template.height==n)
    val icon=BufferedImage(n,n,BufferedImage.TYPE_INT_ARGB)
    val g=icon.createGraphics()
    g.color=java.awt.Color(77,56,60)
    g.fillRect(0,0,n,n)
    g.setRenderingHint(RenderingHints.KEY_INTERPOLATION,RenderingHints.VALUE_INTERPOLATION_BICUBIC)
    val side=if(choice)177 else 144
    val left=422-side/2;val top=245-side/2
    g.drawImage(source,0,0,n,n,left,top,left+side,top+side,null)
    g.dispose()
    for(y in 0 until n)for(x in 0 until n){
        val mask=template.getRGB(x,y)
        val dx=abs(x-95.5);val dy=abs(y-95.5)
        val rim=choice&&(dx>=73 || dy+dx*0.57735>=84)
        val pixel=if(rim)mask else (mask and -0x1000000) or (icon.getRGB(x,y) and 0xffffff)
        icon.setRGB(x,y,pixel)
    }
    return icon
}

suspend fun main(args:Array<String>) {
    val art=Path.of(args[0]);val masters=Path.of(args[1]);val original=Path.of(args[2]);val out=Path.of(args[3])
    fun save(name:String,image:BufferedImage){
        val file=out.resolve(name+".png")
        Files.createDirectories(file.parent)
        check(ImageIO.write(image,"png",file.toFile()))
    }
    sample(art.resolve("Wuna/model/Wuna-P07.psd2live"),"FloatIdle",1){_,frame->
        require(frame.width==832 && frame.height==1248)
        val status=BufferedImage(1024,924,BufferedImage.TYPE_INT_ARGB)
        val g=status.createGraphics()
        g.drawImage(frame,96,12,null)
        g.dispose()
        save("Status",status)
        for(name in listOf("Avatar","ChoiceIcon"))
            save(name,face(frame,ImageIO.read(original.resolve(name+".png").toFile()),name=="ChoiceIcon"))
    }
    sample(art.resolve("Wuna-Adventure/model/Wuna-Adventure-P02.psd2live"),"AdventureIdle",72){i,frame->
        save("Idle/"+(i+1).toString().padStart(3,'0'),sprite(frame))
    }
    // Last boot edge row (zero-based, including antialiasing), independent of flame and cloth edges.
    for((state,soleY) in mapOf("Attack" to 1202,"Skill" to 1236,"Defend" to 1208,"Hit" to 1202)){
        save(state,sprite(ImageIO.read(masters.resolve("$state.png").toFile()),soleY))
    }
    println("P07 independent portrait and icons, P02 idle 72 frames, four poses")
}
