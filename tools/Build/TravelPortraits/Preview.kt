import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.format.compile.FrameSpec
import io.github.psd2live.project.ProjectRepository
import kotlinx.coroutines.runBlocking
import java.awt.*
import java.awt.image.BufferedImage
import java.awt.image.DataBufferByte
import java.io.BufferedOutputStream
import java.nio.file.Path
import javax.imageio.ImageIO
import kotlin.math.*

// Review the editable motions, including one scripted shopkeeper response.
// The native Cubism test checks the corresponding MOCs separately.
fun main(args:Array<String>)=runBlocking<Unit>{
    val art=Path.of(args[0])
    val work=Path.of(args[1])
    val cast=listOf("Olimya","Raven","ChestCat","Nightmare","MageCat","Krisna","Dusk","ClayDoll","SandroneCat")
    val names=listOf("奥莉米娅","报丧偈羽","匣上黑猫","噩梦原型","使魔猫猫","小克莉斯娜","黄昏","星泥人傀","桑多涅喵")
    val width=1920;val height=1080
    val sky=BufferedImage(width,height,BufferedImage.TYPE_3BYTE_BGR)
    val g=sky.createGraphics()
    g.setRenderingHint(RenderingHints.KEY_ANTIALIASING,RenderingHints.VALUE_ANTIALIAS_ON)
    g.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING,RenderingHints.VALUE_TEXT_ANTIALIAS_ON)
    g.paint=RadialGradientPaint(355f,535f,1140f,floatArrayOf(0f,.5f,1f),
        arrayOf(Color(0x51426f),Color(0x251f43),Color(0x121329)))
    g.fillRect(0,0,width,height)
    val serif=Font("SimSun",Font.BOLD,42)
    val sans=Font("Microsoft YaHei",Font.PLAIN,28)
    val gold=Color(0xf6d19b)
    val pearl=Color(0xfff4dd)
    val quiet=Color(0xc0bad6)
    fun text(str:String,at:Int,y:Int,font:Font,ink:Color,center:Boolean=true){
        g.color=ink;g.font=font
        g.drawString(str,at-if(center)g.fontMetrics.stringWidth(str)/2 else 0,y)
    }
    fun diamond(x:Int,y:Int,r:Int){
        g.color=gold;g.fillPolygon(intArrayOf(x-r,x,x+r,x),intArrayOf(y,y-r*2,y,y+r*2),4)
    }
    val rng=java.util.Random(8701)
    repeat(138){g.color=Color(255,216,170,rng.nextInt(130)+36);val d=rng.nextInt(3)+1;g.fillOval(rng.nextInt(650),rng.nextInt(1080),d,d)}
    g.color=Color(245,199,142,85)
    for(r in listOf(280,288,394))g.drawOval(328-r,535-r,2*r,2*r)
    g.drawLine(657,52,657,1028)
    diamond(657,540,6)
    text("次 元 商 店",325,64,sans.deriveFont(23f),gold)
    text(names[0],325,130,serif.deriveFont(47f),pearl)
    text("随身伙伴",735,118,serif.deriveFont(52f),pearl,false)
    text("T E R R I A S     /     F A M I L I A R S",1670,115,sans.deriveFont(20f),gold)
    g.color=Color(246,214,164,130);g.drawLine(735,164,1840,164);diamond(1840,164,4)
    fun centerX(j:Int)=858+j%4*284
    fun baseY(j:Int)=490+j/4*418
    for(j in 0..7){
        val x=centerX(j);val y=baseY(j)
        g.paint=RadialGradientPaint(x.toFloat(),y-128f,140f,floatArrayOf(0f,1f),
            arrayOf(Color(109,88,152,140),Color(78,56,130,0)))
        g.fillOval(x-140,y-268,280,280)
        g.color=Color(255,219,169,78);g.drawLine(x-102,y+21,x+102,y+21)
        diamond(x,y+21,4)
        text(names[j+1],x,y+74,sans,pearl)
    }
    text("L I V E 2 D     /     待 机 与 交 互",1285,1042,sans.deriveFont(19f),quiet)
    g.dispose()
    val release=mutableListOf<()->Unit>()
    val draw=mutableListOf<(Graphics2D,Double)->Unit>()
    try {
        for((i,name) in cast.withIndex()){
            ProjectRepository(writeHeadCache=false).open(art.resolve("$name.psd2live")).use{repo->
                val doc=repo.history.head().snapshot
                val clip=doc.rigEdits.motionClips.single()
                val ir=RigIrCompiler.compile(WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc))
                val renderer=IrFrameRenderer.open(ir,false)
                release.add{renderer.close()}
                val h=if(i==0)908 else 264
                val w=(ir.canvas.width*h/ir.canvas.height).roundToInt()
                val spec=FrameSpec(0f,0f,ir.canvas.width,ir.canvas.height,w,h)
                val img=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB)
                val x=if(i==0)328 else centerX(i-1)
                val y=if(i==0)1080 else baseY(i-1)
                draw.add{graphics,t->
                    val values=MotionClips.sampleAll(clip,t).mapKeys{it.key.raw}.toMutableMap()
                    if(i==0){
                        values["ParamAttentionX"]=sin(t*PI/3).toFloat()
                        values["ParamAttentionY"]=(-sin(t*PI*2/3)*.65).toFloat()
                        values["ParamOffer"]=sin(PI*((t-2.35)/.60).coerceIn(0.0,1.0)).toFloat()
                    }
                    val frame=renderer.render(values,0f,spec,null)
                    img.setRGB(0,0,w,h,frame.argb,0,w)
                    graphics.drawImage(img,x-w/2,y-h,null)
                }
            }
        }
        val movie=work.resolve("Terrias-Travel.mp4")
        val ff=ProcessBuilder(args[2],"-hide_banner","-loglevel","error","-y","-f","rawvideo","-pix_fmt","bgr24",
           "-s","1920x1080","-r","30","-i","pipe:0","-an","-c:v","libx264","-crf","16","-pix_fmt","yuv420p",
           "-movflags","+faststart",movie.toString()).redirectError(ProcessBuilder.Redirect.INHERIT).start()
        val scene=BufferedImage(width,height,BufferedImage.TYPE_3BYTE_BGR)
        val canvas=scene.createGraphics()
        BufferedOutputStream(ff.outputStream,1048576).use{output->
            repeat(180){index->
                canvas.drawImage(sky,0,0,null)
                draw.forEach{it(canvas,index/30.0)}
                if(index==0)ImageIO.write(scene,"png",work.resolve("Terrias-Travel.png").toFile())
                output.write((scene.raster.dataBuffer as DataBufferByte).data)
            }
        }
        canvas.dispose()
        check(ff.waitFor()==0)
        println(movie)
    }finally{release.forEach{it()}}
}
