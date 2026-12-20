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

suspend fun main(args: Array<String>) {
    val output = Files.createDirectories(Path.of(args[1]))
    val out = Files.createDirectories(output.resolve("Skins/WhiteSun/Live2D"))
    Files.createDirectories(out.resolve("Textures"))
    Files.createDirectories(out.resolve("Motions"))
    ProjectRepository(writeHeadCache = false).open(Path.of(args[0])).use { repo ->
        val doc = repo.history.head().snapshot
        val preview = WorkspacePreviewBuilder(deferRuntimeBundles = true).build(doc)
        val idle = doc.rigEdits.motionClips.single { it.name == "FloatIdle" }
        val ir = RigIrCompiler.compile(preview)
        check(ir.authoring.runtime == "Cubism50")
        val runtime = separateBindings(ir)
        val bundle = Moc3Target.bundle(runtime, ExportOptions("Wuna", emptyMap(), emptyMap()))
        fun content(name: String) = bundle.files.single { it.name.substringAfterLast('/') == name }.bytes
        check(bundle.files.count { it.name.endsWith(".png") } == 2)
        Files.write(out.resolve("Textures/Texture00.png"), content("texture_00.png"))
        Files.write(out.resolve("Textures/Texture01.png"), content("texture_01.png"))
        Files.write(out.resolve("Wuna.moc3"), content("Wuna.moc3"))
        Files.write(out.resolve("Wuna.cdi3.json"), content("Wuna.cdi3.json"))
        val motion = Json.parseToJsonElement(content("Wuna.floatIdle.motion3.json").decodeToString())
        Files.writeString(out.resolve("Motions/FloatIdle.motion3.json"), motion.toString() + "\n")
        Files.writeString(output.resolve("export-report.txt"), bundle.report.toString())
        val width = ir.canvas.width.toInt()
        val height = ir.canvas.height.toInt()
        val spec = FrameSpec(0f, 0f, ir.canvas.width, ir.canvas.height, width, height)
        val renderer = IrFrameRenderer.open(ir, false)
        val frame = try {
            renderer.render(MotionClips.sampleAll(idle, 0.0).mapKeys { it.key.raw }, 0f, spec, null)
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
