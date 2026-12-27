import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.project.*
import io.github.psd2live.core.*
import io.github.psd2live.format.compile.FrameSpec
import io.github.psd2live.format.eval.IrDeformationEvaluator
import java.awt.image.BufferedImage
import java.nio.file.*
import javax.imageio.ImageIO
import kotlin.math.*

private fun save(frame:IntArray, side:Int, path:Path) {
    val im=BufferedImage(side,side,BufferedImage.TYPE_INT_ARGB)
    im.setRGB(0,0,side,side,frame,0,side)
    check(ImageIO.write(im,"png",path.toFile()))
}

// Use the same premultiplied 4 x 4 box as the adventure body exporter.
private fun gameFrame(src:IntArray):IntArray {
    val out=IntArray(384*384)
    for(y in 0..255) for(x in 0..255){
        var a=0; var r=0; var g=0; var b=0
        for(dy in 0..3) for(dx in 0..3) {
            val p=src[(y*4+dy)*1024+x*4+dx]
            val t=p ushr 24
            a+=t;r+=t*(p ushr 16 and 255);g+=t*(p ushr 8 and 255);b+=t*(p and 255)
        }
        if(a<8) continue
        fun ch(n:Int)=(n+a/2)/a
        out[(y+64)*384+x+64]=((a+8)/16 shl 24) or (ch(r) shl 16) or (ch(g) shl 8) or ch(b)
    }
    return out
}

suspend fun main(args:Array<String>){
    java.util.Locale.setDefault(java.util.Locale.ROOT)
    val model=Path.of(args[0])
    val work=Path.of(args[1])
    val shipped=Path.of(args[2])
    val body=Files.createDirectories(work.resolve("Body"))
    val metal=Files.createDirectories(work.resolve("Ring"))
    val spec=FrameSpec(0f,0f,1024f,1024f,1024,1024)
    val wheelSpec=FrameSpec(192f,0f,640f,400f,640,400)
    ProjectRepository(writeHeadCache=false).open(model).use{repo->
        val doc=repo.history.head().snapshot
        val idle=doc.rigEdits.motionClips.single{it.name=="AdventureIdle"}
        check(idle.loop && idle.duration==6f)
        val build=WorkspacePreviewBuilder(deferRuntimeBundles=true)
        val original=build.build(doc)
        val ir=RigIrCompiler.compile(original)
        val layers=original.rig.layerIdByDrawableId
        val halo=layers.entries.single{it.value=="Halo"}.key
        val head=layers.entries.single{it.value=="Head"}.key
        val actor=layers.keys-halo
        check(actor.size==39)
        val raw=IrFrameRenderer.open(ir,false)
        val clean=IrFrameRenderer.open(ir,false)
        val anchors=mutableListOf<String>()
        val base=IrDeformationEvaluator.evaluate(ir,emptyMap()).worldPositions
        var compared=0;var exact=0;var worst=0.0;var maxBodyDiff=0;var diffs=0L
        val clipStart=MotionClips.sampleAll(idle,0.0).mapKeys{it.key.raw}
        val end=idle.curves.associate{it.parameterId to it.keys.last().value}
        try{
            check(clean.render(clipStart,0f,spec,actor).argb.copyOf().contentEquals(clean.render(end,0f,spec,actor).argb))
            for (tick in 0 until 360 step 5) {
                val p=MotionClips.sampleAll(idle,tick/60.0).mapKeys{it.key.raw}
                val ring=raw.render(p,0f,wheelSpec,setOf(halo)).argb
                val ringFrame=BufferedImage(640,400,BufferedImage.TYPE_INT_ARGB)
                ringFrame.setRGB(0,0,640,400,ring,0,640)
                val rendered=metal.resolve("$tick.png")
                check(ImageIO.write(ringFrame,"png",rendered.toFile()))
                val frame=clean.render(p,0f,spec,actor).argb
                val coord=IrDeformationEvaluator.evaluate(ir,p).worldPositions
                // Fit a rigid transform to each of the two existing meshes, in PSD pixels.
                fun follow(id:String,x:Double,y:Double):Triple<Double,Double,Double>{
                    val ref=base.getValue(id)
                    val moved=coord.getValue(id)
                    val i=(ref.indices step 2).minBy{hypot(ref[it]-x,ref[it+1]+y)}
                    val j=(ref.indices step 2).maxBy{hypot(ref[it]-ref[i],ref[it+1]-ref[i+1])}
                    fun angle(a:FloatArray)=atan2((a[i+1]-a[j+1]).toDouble(),(a[j]-a[i]).toDouble())
                    val a=angle(moved)-angle(ref)
                    val c=cos(a);val s=sin(a)
                    fun tx(q:Double,z:Double)=moved[i]+(q-ref[i])*c-(z+ref[i+1])*s
                    fun ty(q:Double,z:Double)=-moved[i+1]+(q-ref[i])*s+(z+ref[i+1])*c
                    if(id==halo)for(k in ref.indices step 2){
                        val u=ref[k].toDouble();val v=-ref[k+1].toDouble()
                        worst=max(worst,hypot(tx(u,v)-moved[k],ty(u,v)+moved[k+1]))
                    }
                    return Triple(tx(x,y),ty(x,y),atan2(s,c))
                }
                val (hx,hy,ha)=follow(halo,509.0,197.0)
                val (cx,cy,ca)=follow(head,512.0,144.0)
                val hair=(0..220).first{y->(430..590).any{x->frame[y*1024+x] ushr 24>127}}
                check(hair>115){"Old halo still visible $tick $hair"}
                anchors+="[%.4f,%.4f,%.7f,%.4f,%.4f,%.7f,%d]".format(hx,hy,ha,cx,cy,ca,hair)
                save(frame,1024,body.resolve("$tick.png"))
                val whole=raw.render(p,0f,spec,null).argb
                var diff=0
                for(k in whole.indices) if(whole[k]!=frame[k]){
                    val x=k%1024; val y=k/1024
                    check(x in 195..800 && y<=400){"Pixels outside halo $x $y"}
                    diff++
                }
                check(diff>1500){"No difference for Halo"}
                maxBodyDiff=max(maxBodyDiff,diff)
                val filename="%03d.png".format(tick/5+1)
                val reference=ImageIO.read(shipped.resolve(filename).toFile()).getRGB(0,0,384,384,null,0,384)
                val baseline=gameFrame(whole)
                val count=baseline.indices.count{baseline[it]!=reference[it]}
                compared++;if(count==0)exact++
                diffs+=count
                if(tick%60==0)println("$tick "+anchors.last())
            }
        }finally{clean.close();raw.close()}
        check(exact==72 && compared==72){"Native idle has changed"}
        val summary="P02 / AdventureIdle: ${anchors.size} poses, ${layers.size} layers, ${idle.curves.size} curves. Closing pose matches. Residual of a rigid-only approximation $worst px, using the native Halo mesh instead. Unmodified export matching current game sprites $exact/$compared. Pixel differences $diffs. Maximum pixels behind actor changed by hiding Halo $maxBodyDiff."
        println(summary)
        Files.writeString(work.resolve("Anchors.json"),anchors.joinToString(",\n","[","]"))
        Files.writeString(work.resolve("Check.txt"),summary)
    }
}
