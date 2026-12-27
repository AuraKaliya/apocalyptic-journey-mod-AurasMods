import io.github.psd2live.project.ProjectRepository
import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.format.compile.FrameSpec
import java.awt.image.BufferedImage
import java.nio.file.*
import kotlin.math.*

private fun bitmap(argb:IntArray,w:Int,h:Int)=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB).also{
    it.setRGB(0,0,w,h,argb,0,w)
}
// Premultiply by alpha for filtering. The nominal 256-pixel content area is
// shifted vertically to register the supporting foot at y=312.
private val floating=name=="Columbina-Adventure"
private val verticalOrigin=when(name){"Olimya-Adventure"->62;"Columbina-Adventure"->63;else->66}
private fun sprite(raw:IntArray):IntArray {
    val px=IntArray(384*384)
    for(y in 0 until 256)for(x in 0 until 256){
        var a=0;var r=0;var g=0;var b=0
        for(dy in 0..3)for(dx in 0..3){
            val p=raw[(4*y+dy)*1024+4*x+dx]
            val t=p ushr 24
            a+=t;r+=t*(p ushr 16 and 255);g+=t*(p ushr 8 and 255);b+=t*(p and 255)
        }
        if(a<8)continue
        fun channel(v:Int)=(v+a/2)/a
        px[(y+verticalOrigin)*384+x+64]=((a+8)/16 shl 24) or (channel(r) shl 16) or (channel(g) shl 8) or channel(b)
    }
    return px
}

internal suspend fun verify(mode:String) {
    val out=Files.createDirectories(root.resolve("输出/Idle"))
    val preview=Files.createDirectories(root.resolve("preview"))
    val report=Files.createDirectories(root.resolve("reports"))
    val checks=StringBuilder()
    ProjectRepository(writeHeadCache=false).open(output.resolve("$name.psd2live")).use {repo->
        val doc=repo.history.head().snapshot
        val clip=doc.rigEdits.motionClips.single{it.name=="AdventureIdle"}
        check(clip.loop && clip.duration==6f && clip.fps==60f)
        val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
        val rig=pre.rig.puppet
        val spec=FrameSpec(0f,0f,1024f,1024f,1024,1024)
        val ir=RigIrCompiler.compile(pre)
        val renderer=IrFrameRenderer.open(ir,false)
        try {
            fun draw(pose:Map<String,Float>)=renderer.render(pose,0f,spec,null).argb
            fun frame(i:Int)=draw(MotionClips.sampleAll(clip,i/60.0).mapKeys{it.key.raw})
            val first=frame(0)
            check(first.contentEquals(draw(clip.curves.associate{it.parameterId to it.keys.last().value})))
            checks.appendLine("Closed 6s / 60 Hz, ${ir.meshes.size} meshes / ${clip.curves.size} tracks / ${joints.size} bones")
            val neutral=draw(emptyMap())
            png(bitmap(neutral,1024,1024),preview.resolve("Neutral.png"))
            if(mode=="export"){
                val actorFile=when(name){
                    "Olimya-Adventure"->"../Olimya/model/Olimya.psd2live"
                    "Columbina-Adventure"->"../Columbina/model/Columbina.psd2live"
                    else->"../Loneer-Starlake/model/Loneer-Starlake-Actor.psd2live"
                }
                ProjectRepository(writeHeadCache=false).open(root.resolve(actorFile)).use { portrait->
                    val actor=portrait.history.head().snapshot
                    val image=RigIrCompiler.compile(WorkspacePreviewBuilder(deferRuntimeBundles=true).build(actor))
                    val painter=IrFrameRenderer.open(image,false)
                    try{
                        val state=MotionClips.sampleAll(actor.rigEdits.motionClips.single(),0.0).mapKeys{it.key.raw}
                        val data=painter.render(state,0f,FrameSpec(0f,0f,832f,1248f,832,1248),null)
                        png(bitmap(data.argb,832,1248),out.parent.resolve("Actor.png"))
                    }finally{painter.close()}
                }
            }
            if(mode=="check"){
                for(p in rig.parameters){
                    val id=p.id.raw
                    val c=clip.curves.single{it.parameterId==id}
                    // Motion is observable only with the two glints switched on.
                    // For the opacity test keep them away from the opaque star.
                    val probe=when(id){
                        "ParamOrbitX","ParamOrbitY"->mapOf("ParamOrbitGold" to 1f,"ParamOrbitIce" to .7f)
                        "ParamOrbitGold","ParamOrbitIce"->mapOf("ParamOrbitX" to .92f)
                        else->emptyMap()
                    }
                    val lo=draw(probe+(id to c.keys.minOf{it.value}))
                    val hi=draw(probe+(id to c.keys.maxOf{it.value}))
                    val count=lo.indices.count{lo[it]!=hi[it]}
                    checks.appendLine("$id response $count")
                    check(count>0){"No response $id"}
                }
                fun blink(x:Float)=draw(mapOf("ParamEyeLOpen" to 0f,"ParamEyeROpen" to 0f,"ParamEyeBallX" to x))
                if(floating)check(rig.parameters.none{it.id.raw.startsWith("ParamEye")})
                else check(blink(1f).contentEquals(blink(-1f)))
            }
            val stamps=mutableSetOf<Int>()
            val feet=mutableSetOf<Int>()
            val levels=mutableSetOf<Int>()
            val dir=if(mode=="export") Files.createDirectories(root.resolve("build/Full")) else null
            for(i in 0 until frames){
                val raw=frame(i)
                if(dir!=null)png(bitmap(raw,1024,1024),dir.resolve("%03d.png".format(i)))
                if(i%5!=0)continue
                val px=sprite(raw)
                val bottom=px.indexOfLast{it ushr 24>25}/384
                if(floating){
                    check(bottom in 300..316){"Hover out of bounds at $bottom on frame $i"}
                    levels+=bottom
                }else check(bottom==312){"Foot at $bottom on frame $i"}
                check(stamps.add(px.contentHashCode()))
                feet+=px.copyOfRange(384*300,px.size).contentHashCode()
                if(dir!=null)png(bitmap(px,384,384),out.resolve("%03d.png".format(1+i/5)))
            }
            if(floating){
                check(levels.max()-levels.min()>=3){"No visible float"}
                checks.appendLine("360 poses / ${stamps.size} unique sprites / hover y=${levels.min()}..${levels.max()}")
            }else{
                check(feet.size==1){"foot drift"}
                checks.appendLine("360 poses / ${stamps.size} unique sprites / constant foot y=312")
            }
            Files.writeString(report.resolve("$mode.txt"),checks)
            println(checks)
        }finally{renderer.close()}
    }
}
