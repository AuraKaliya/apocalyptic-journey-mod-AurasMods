import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.algorithms.motion.*
import io.github.psd2live.history.WorkspaceHistoryTree
import io.github.psd2live.project.*
import io.github.psd2live.core.*
import io.github.psd2live.format.compile.FrameSpec
import io.github.psd2live.format.compile.ExportOptions
import io.github.psd2live.format.model.*
import io.github.psd2live.targets.cubism.Moc3Target
import java.nio.file.Files
import java.nio.file.Path
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.Executors
import java.util.concurrent.Callable
import kotlin.math.*

private const val fps=60
private const val frames=150
private const val label="DawnAnswer"
private fun smooth(x:Double):Double=x.coerceIn(0.0,1.0).let{it*it*(3-2*it)}

// Body, cloth and the animated background have independent timing. Override
// the eyes and the light in the palm specifically for the one-shot gesture.
private fun gesture(idle:MotionClip):MotionClip {
    val samples=(0..frames).map{i->
        val t=i.toDouble()/fps
        fun ease(b:Double,e:Double)=smooth((t-b)/(e-b))
        val close=ease(.10,.56)-ease(1.13,1.54)
        val light=ease(.60,1.24)-.82*ease(1.48,2.48)
        val pose=.35+1.12*t+1.1*ease(.50,1.28)+1.04*ease(1.5,2.5)
        val body=MotionClips.sampleAll(idle,pose).mapKeys{it.key.raw}
        val sky=MotionClips.sampleAll(idle,2.1+1.85*t).mapKeys{it.key.raw}
        val cloth=MotionClips.sampleAll(idle,pose-.16*light).mapKeys{it.key.raw}
        val tip=exp(-((t-1.17)/.20).pow(2))
        body.mapValues{(name,v)->when(name.removePrefix("Param")){
            "EyeLOpen","EyeROpen" -> (1.0-.98*close).toFloat()
            "EyeBallY" -> (.18+.55*ease(.76,1.42)-.48*ease(1.62,2.40)).toFloat()
            "Head" -> (.12+1.02*close-2.32*ease(.94,1.58)+1.1*ease(1.72,2.5)).toFloat()
            "StarHeight" -> (-.64+.95*ease(.4,1.03)-.54*tip+.56*light).toFloat()
            "Pulse" -> (-.66+1.12*light+.42*tip).toFloat()
            "PalmGold","Beacon","EyeSpark" -> (.06+.74*light+.17*tip).toFloat()
            "Star" -> (-2.6+6.2*ease(.31,1.29)-3.1*ease(1.32,2.39)).toFloat()
            "Radiance" -> (.69+.31*light).toFloat()
            "MSPrayers" -> (.48+.48*light).toFloat()
            "MSAnswer" -> (.04+.92*ease(1.28,1.72)-.56*ease(1.96,2.5)).toFloat()
            else -> when {
                name.startsWith("ParamMS")->sky.getValue(name)
                listOf("Hair","Sash","Hem","Silk","Plait","Veil","Sleeve").any{name.contains(it)}->cloth.getValue(name)
                else->v
            }
        }}
    }
    val tracks=idle.curves.map{ track->
        MotionCurve(track.parameterId,samples.mapIndexed{i,pose->
            MotionKey(i.toFloat()/fps,pose.getValue(track.parameterId),MotionInterpolation.LINEAR)
        })
    }
    return MotionClip(label,label,loop=false,duration=frames.toFloat()/fps,fps=fps.toFloat(),fadeIn=0f,fadeOut=0f,curves=tracks)
}

private suspend fun save(source:Path,destination:Path,cache:Path) {
    val repo=ProjectRepository(writeHeadCache=false)
    repo.open(source).use{opened->
        val prev=opened.history.head().snapshot
        val original=prev.rigEdits.motionClips.single()
        check(original.name=="StarlakeIdle"&&original.loop)
        val doc=prev.copy(rigEdits=prev.rigEdits.copy(motionClips=listOf(gesture(original))))
        val rev=WorkspaceRevisions.of(doc)
        val tree=WorkspaceHistoryTree(doc,rev,rev)
        val store=WorkspaceStore(cache.resolve("document"))
        store.persistHistory(label,tree.state())
        repo.save(ProjectSaveCapture(label,tree.state(),opened.presentation,opened.source,store),destination)
    }
}

suspend fun main(args:Array<String>) {
    val src=Path.of(args[0])
    val out=Files.createDirectories(Path.of(args[1]))
    val cache=Files.createDirectories(Path.of(args[2]))
    val dest=out.resolve("Prayer.psd2live")
    if("--existing" !in args)save(src,dest,cache)
    ProjectRepository(writeHeadCache=false).open(dest).use{opened->
        val doc=opened.history.head().snapshot
        val action=doc.rigEdits.motionClips.single()
        val preview=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
        val ir=RigIrCompiler.compile(preview)
        val tracks=action.curves
        check(action.name==label&&!action.loop&&action.duration==2.5f&&tracks.size==215)
        check(tracks.all{it.keys.size==frames+1&&it.keys.last().time==action.duration})
        println("Reopened $label, ${tracks.size} tracks, ${ir.meshes.size} meshes, ${ir.deformers.size} deformers, runtime ${ir.authoring.runtime}")
        val w=1792;val h=1008
        check(ir.canvas.width.toInt()==w&&ir.canvas.height.toInt()==h)
        fun frame(i:Int)=MotionClips.sampleAll(action,i.toDouble()/fps).mapKeys{it.key.raw}
        check(frame(38).getValue("ParamEyeLOpen")<.1f&&frame(95).getValue("ParamEyeLOpen")>.9f)
        val spec=FrameSpec(0f,0f,w.toFloat(),h.toFloat(),w,h,0)
        val path=cache.resolve("Prayer.mov")
        if("--no-film" !in args) {
            val ff=ProcessBuilder(args[3],"-nostdin","-y","-loglevel","error","-f","rawvideo","-pixel_format","bgra",
                "-video_size","${w}x$h","-framerate","60","-i","pipe:0","-c:v","qtrle",path.toString())
                .redirectError(ProcessBuilder.Redirect.INHERIT).start()
            val lanes=List(3){IrFrameRenderer.open(ir,false)}
            val pool=Executors.newFixedThreadPool(lanes.size)
            try{
                ff.outputStream.buffered(1 shl 20).use{stream->
                    val buffer=ByteBuffer.allocate(4*w*h).order(ByteOrder.LITTLE_ENDIAN)
                    fun queue(i:Int)=pool.submit(Callable{lanes[i%lanes.size].render(frame(i),0f,spec,null).argb})
                    val pending=Array(lanes.size){queue(it)}
                    for(i in 0 until frames) {
                        val slot=i%lanes.size
                        val colors=pending[slot].get()
                        buffer.asIntBuffer().put(colors)
                        if(i+lanes.size<frames)pending[slot]=queue(i+lanes.size)
                        stream.write(buffer.array())
                    }
                }
                check(ff.waitFor()==0)
                println("Rendered $frames poses at $fps fps")
            } finally {
                pool.shutdown()
                pool.awaitTermination(60,java.util.concurrent.TimeUnit.SECONDS)
                lanes.forEach{it.close()}
                if(ff.isAlive)ff.destroy()
            }
        }
        val bundle=Moc3Target.bundle(separateBindings(ir),ExportOptions("Prayer",emptyMap(),emptyMap()))
        val export=Files.createDirectories(cache.resolve("Cubism"))
        Files.writeString(cache.resolve("CubismExport.txt"),bundle.report.toString())
        for(f in bundle.files){
            val file=export.resolve(f.name).normalize()
            check(file.startsWith(export))
            Files.createDirectories(file.parent)
            Files.write(file,f.bytes)
            println("Exported ${f.name} ${f.bytes.size}")
        }
    }
}
