import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.project.ProjectRepository
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.format.compile.ExportOptions
import io.github.psd2live.format.compile.FrameSpec
import io.github.psd2live.format.eval.IrDeformationEvaluator
import io.github.psd2live.format.model.*
import io.github.psd2live.targets.cubism.Moc3Target
import java.awt.image.BufferedImage
import java.io.BufferedOutputStream
import java.io.DataOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.file.Files
import java.nio.file.Path
import javax.imageio.ImageIO
import kotlinx.serialization.json.Json

// Cubism needs distinct normal and blend-shape parameters, even when the author drives both
// from one curve. Keep the native document untouched. Duplicate only axes used in both spaces.
internal fun separateBindings(ir: RigIR): RigIR {
    val regular = mutableSetOf<String>()
    val shapes = mutableSetOf<String>()
    fun axes(grid: KeyGrid<*>?) { grid?.axes?.forEach { regular += it.parameter } }
    fun inspect(channels: Map<Channel, KeyGrid<ChannelValue>>, bindings: List<BlendBinding<*>>) {
        channels.values.forEach(::axes)
        bindings.forEach { shapes += it.parameter }
    }
    for (m in ir.meshes) { axes(m.offsets); inspect(m.channels, m.shapes) }
    for (part in ir.parts) inspect(part.channels, part.shapes)
    for (d in ir.deformers) when (d) {
        is Deformer.Rotation -> { axes(d.pivot); inspect(d.channels, d.shapes) }
        is Deformer.Warp -> { axes(d.lattice); inspect(d.channels, d.shapes) }
    }
    check(ir.glues.isEmpty())
    val aliases = regular.intersect(shapes).associateWith { it + "Blend" }
    val original = ir.parameters.map { it.copy(blend = it.id in shapes && it.id !in regular) }
    val mirrors = original.filter { it.id in aliases }.map { it.copy(id = aliases.getValue(it.id), blend = true) }
    fun <T> remap(bindings: List<BlendBinding<T>>) = bindings.map {
        it.copy(parameter = aliases[it.parameter] ?: it.parameter)
    }
    val clips = ir.clips.map { clip ->
        val extra = clip.curves.mapNotNull { c -> aliases[c.parameter]?.let { c.copy(parameter = it) } }
        check(extra.size == mirrors.size)
        clip.copy(curves = clip.curves + extra)
    }
    println("Parameters ${original.size}, shared axes ${mirrors.size}, meshes ${ir.meshes.size}")
    return ir.copy(parameters = original + mirrors, clips = clips,
        meshes = ir.meshes.map { it.copy(shapes = remap(it.shapes)) },
        parts = ir.parts.map { it.copy(shapes = remap(it.shapes)) },
        deformers = ir.deformers.map { d -> when(d) {
            is Deformer.Rotation -> d.copy(shapes = remap(d.shapes))
            is Deformer.Warp -> d.copy(shapes = remap(d.shapes))
        } })
}

// Cubism 5.0 does not have the author's Screen mode. For a local backplate
// colour B, Screen(S, B) = S + (1 - S) * B. Use this tint with normal alpha
// over the actual surface. Keep all additive shape deltas relative to it.
private fun calibratedLight(m:Mesh, invitation:Boolean):Mesh{
    if(m.blend!=ColorBlend.SCREEN)return m
    check(m.alphaBlend==AlphaBlend.OVER && Channel.SCREEN_COLOR !in m.channels)
    val base=if(invitation)when(m.name){
        "Amethyst","Gem","StarFire","DropFire","Fob","Tassel" -> Rgb(.38f,.22f,.48f)
        "Wax","Foil","BellGold","CuffGold","Links","HemGoldL","HemGoldR","Glass","Lotus" -> Rgb(.77f,.62f,.44f)
        "MilkyWay","CapeStars","HookGold","HairRim" -> Rgb(.27f,.25f,.38f)
        "Sea","VineSun","LeafLight","Finial","GoldDust" -> Rgb(.65f,.52f,.38f)
        else -> Rgb(.36f,.27f,.24f)
    } else when(m.name){
        "BraidSun","BraidMoon","VeilSilver","BowSilver" -> Rgb(.73f,.75f,.85f)
        "FaceDawn","AnklePearl","FarPearl","PalmLight" -> Rgb(.92f,.79f,.77f)
        "TouchLight","Ivory" -> Rgb(.81f,.77f,.81f)
        "EarringR","EarringL","CharmFire","ChainStar","ChainFire" -> Rgb(.66f,.60f,.55f)
        "WatchGlass","StitchLeft","StitchRight","StarSeamsL","StarSeamsR" -> Rgb(.25f,.30f,.47f)
        "Sunburst","Satellites" -> Rgb(.42f,.38f,.39f)
        "EastSilk","WestSilk","OpalNear","OpalFar" -> Rgb(.09f,.14f,.24f)
        else -> Rgb(.17f,.21f,.32f)
    }
    return m.copy(blend=ColorBlend.NORMAL,screen=base,shapes=m.shapes.map{b->
        b.copy(shapes=b.shapes.map{s->s?.copy(screen=base)})
    })
}

suspend fun main(args: Array<String>) {
    val starlake = "--starlake" in args
    val invitation = "--invitation" in args
    val (actor, clipName, skin) = when {
        invitation -> Triple("Olimya","GoldenLetterIdle","Invitation")
        starlake -> Triple("Loneer","StarlakeIdle","Starlake")
        else -> Triple("Wuna","FloatIdle","WhiteSun")
    }
    val output = Files.createDirectories(Path.of(args[1]))
    val out = Files.createDirectories(output.resolve("Skins/$skin/Live2D"))
    Files.createDirectories(out.resolve("Textures"))
    Files.createDirectories(out.resolve("Motions"))
    ProjectRepository(writeHeadCache = false).open(Path.of(args[0])).use { repo ->
        val doc = repo.history.head().snapshot
        val preview = WorkspacePreviewBuilder(deferRuntimeBundles = true).build(doc)
        val idle = doc.rigEdits.motionClips.single { it.name == clipName }
        check(idle.loop && idle.duration.toDouble()==12.0)
        val ir = RigIrCompiler.compile(preview)
        check(ir.authoring.runtime == "Cubism50")
        val lit = if (starlake || invitation) ir.copy(meshes = ir.meshes.map { calibratedLight(it,invitation) }) else ir
        if (invitation) println("Light layers: " + ir.meshes.filter { it.blend == ColorBlend.SCREEN }.map { it.name })
        val runtime = separateBindings(lit)
        val bundle = Moc3Target.bundle(runtime, ExportOptions(actor, emptyMap(), emptyMap()))
        fun content(name: String) = bundle.files.single { it.name.substringAfterLast('/') == name }.bytes
        val pages=bundle.files.count { it.name.endsWith(".png") }
        println("Texture pages $pages, eyes "+preview.rig.layerIdByDrawableId.filterValues{it.startsWith("Eye")})
        check(pages==(if(starlake || invitation) 1 else 2)) { "Update the model entry and registered atlas dependencies together." }
        repeat(pages) {
            val index=it.toString().padStart(2,'0')
            Files.write(out.resolve("Textures/Texture$index.png"),content("texture_$index.png"))
        }
        for(file in listOf("$actor.moc3","$actor.cdi3.json"))Files.write(out.resolve(file),content(file))
        val motion = Json.parseToJsonElement(content("$actor.${clipName.replaceFirstChar{it.lowercase()}}.motion3.json").decodeToString())
        Files.writeString(out.resolve("Motions/$clipName.motion3.json"), motion.toString() + "\n")
        Files.writeString(output.resolve("export-report.txt"), bundle.report.toString())
        val width = ir.canvas.width.toInt()
        val height = ir.canvas.height.toInt()
        val spec = FrameSpec(0f, 0f, ir.canvas.width, ir.canvas.height, width, height)
        val renderer = IrFrameRenderer.open(lit, false)
        fun sample(time:Double) = renderer.render(MotionClips.sampleAll(idle,time).mapKeys { it.key.raw },0f,spec,null)
        val frame = try {
            val video=args.indexOf("--video")
            if(video>=0)reviewVideo(args[video+1],args[video+2],width,height){sample(it).argb}
            sample(0.0)
        } finally {
            renderer.close()
        }
        val poster = BufferedImage(width, height, BufferedImage.TYPE_INT_ARGB)
        poster.setRGB(0, 0, width, height, frame.argb, 0, width)
        ImageIO.write(poster, "png", out.resolve("Poster.png").toFile())
        if ("--reference" !in args) return
        // Independent ground truth. Evaluate the original rig, before separating bindings or lowering to MOC.
        DataOutputStream(BufferedOutputStream(Files.newOutputStream(output.resolve("poses.bin")), 1 shl 20)).use { f ->
            val names = preview.rig.layerIdByDrawableId
            val ids = ir.meshes.map { it.id }
            f.writeInt(ids.size)
            for (id in ids) {
                f.writeUTF(id)
                f.writeUTF(names.getValue(id))
            }
            for (i in 0..720) {
                val state = MotionClips.sampleAll(idle, i / 60.0).mapKeys { it.key.raw }
                val pose = IrDeformationEvaluator.evaluate(ir, state)
                for (id in ids) {
                    val xy = pose.worldPositions.getValue(id)
                    f.writeFloat(pose.opacity[id] ?: 1f)
                    f.writeFloat(pose.drawOrder[id] ?: 0f)
                    f.writeInt(xy.size)
                    for (x in xy) f.writeFloat(x)
                }
            }
        }
    }
}

// Authoring preview of the same colour conversion used by the poster and MOC.
// Pipe straight BGRA pixels so transparent edges are composited only once.
private fun reviewVideo(ffmpeg:String,target:String,w:Int,h:Int,frame:(Double)->IntArray) {
    val process=ProcessBuilder(ffmpeg,"-v","error","-y","-f","rawvideo","-pixel_format","bgra",
        "-video_size","${w}x$h","-framerate","60","-i","pipe:0","-f","lavfi","-i",
        "color=c=0x10192f:s=${w}x$h:r=60:d=12","-filter_complex",
        "[1:v][0:v]overlay=shortest=1:format=auto,format=yuv420p","-an","-c:v","libx264",
        "-threads","4","-crf","15","-preset","veryfast","-movflags","+faststart",target)
        .redirectError(ProcessBuilder.Redirect.INHERIT).start()
    try {
        val data=ByteBuffer.allocate(w*h*4).order(ByteOrder.LITTLE_ENDIAN)
        process.outputStream.use { pipe ->
            for(i in 0 until 720) {
                data.asIntBuffer().put(frame(i/60.0))
                pipe.write(data.array())
            }
        }
        check(process.waitFor()==0){"Portrait preview encoding failed"}
    } finally {
        if(process.isAlive)process.destroy()
    }
}
