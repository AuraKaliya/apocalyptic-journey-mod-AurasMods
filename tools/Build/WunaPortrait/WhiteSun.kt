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

// Preserve the game's canvas and P02 exporter sampling origin. Never fit individual poses to their alpha bounds.
private fun sprite(frame:BufferedImage,pose:Boolean=false):BufferedImage {
    require(frame.width==1024 && frame.height==1024 && frame.colorModel.hasAlpha())
    val raw=frame.getRGB(0,0,1024,1024,null,0,1024)
    val out=BufferedImage(384,384,BufferedImage.TYPE_INT_ARGB)
    for(y in 0 until 256)for(x in 0 until 256){
        var a=0;var r=0;var g=0;var b=0
        for(dy in 0..3)for(dx in 0..3){
            val p=raw[(4*y+dy)*1024+4*x+dx]
            val t=p ushr 24
            a+=t;r+=t*(p ushr 16 and 255);g+=t*(p ushr 8 and 255);b+=t*(p and 255)
        }
        if(a<8 || (pose && a<24))continue
        fun channel(v:Int)=(v+a/2)/a
        out.setRGB(x+64,y+64,((a+8)/16 shl 24) or (channel(r) shl 16) or (channel(g) shl 8) or channel(b))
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
    for(state in listOf("Attack","Skill","Defend","Hit")){
        val file=if(state=="Attack")"AttackK03.png" else state+".png"
        save(state,sprite(ImageIO.read(masters.resolve(file).toFile()),pose=true))
    }
    println("P07 independent portrait and icons, P02 idle 72 frames, four poses")
}
