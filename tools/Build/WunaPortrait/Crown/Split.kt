import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.project.*
import io.github.psd2live.core.*
import io.github.psd2live.format.compile.FrameSpec
import java.awt.image.BufferedImage
import java.nio.file.*
import javax.imageio.ImageIO

import java.awt.geom.Path2D

// Coverage is defined in P02 bind-pose pixels. UVs, skin weights, motion,
// drawable order and the original P02 atlas are shared by both passes.
private fun contour(s:String):Path2D.Double {
    val xy=s.split(" ").map{it.toDouble()}
    return Path2D.Double().apply {
        moveTo(xy[0],xy[1])
        for(k in 2 until xy.size step 2)lineTo(xy[k],xy[k+1])
        closePath()
    }
}

private fun maskedRig(pre:RigPreviewModel,source:BufferedImage):RigPreviewModel {
    val a=pre.atlas
    check(a.fit==1f && a.pages.size==1 && source.width==1024 && source.height==1024)
    val png=a.pages.single().image
    val page=BufferedImage(png.colorModel,png.copyData(null),png.isAlphaPremultiplied,null)
    fun matte(name:String,ox:Int,oy:Int,path:String,reveal:Boolean=false) {
        val p=a.placementByLayerId.getValue(name)
        check(p.rotation==0f && p.scaleX==1f && p.scaleY==1f && p.page==0)
        val shape=contour(path)
        val b=shape.bounds
        for(y in b.y until b.y+b.height)for(x in b.x until b.x+b.width){
            if(x-ox !in 0 until p.width || y-oy !in 0 until p.height)continue
            val u=p.x+x-ox; val v=p.y+y-oy
            val before=page.getRGB(u,v); val alpha=before ushr 24
            if(!reveal && alpha==0)continue
            var coverage=0
            for(j in 0..3)for(i in 0..3)if(shape.contains(x+(i+.5)/4,y+(j+.5)/4))coverage++
            if(coverage==0)continue
            if(reveal) {
                val original=source.getRGB(x,y)
                val lifted=((original ushr 24)*coverage+8)/16
                if(lifted>alpha)page.setRGB(u,v,(original and 0xffffff) or (lifted shl 24))
            } else {
                val keep=(alpha*(16-coverage)+8)/16
                page.setRGB(u,v,(before and 0xffffff) or (keep shl 24))
            }
        }
    }
    fun left(s:String)=matte("HairLeft",280,226,s)
    fun right(s:String)=matte("HairRight",523,246,s)

    // The fine lock near the temple crosses behind a radial spike. The
    // source has the whole strand. Retain its missing run on the hair mesh.
    matte("HairLeft",280,226,"402 264 409 256 416 249.5 425 243 437 233 441 237 428 247 416 255 408 262 404 267",true)
    left("412 261 420 254 427 248 432 245.8 432 250 427 254 418 260")
    // The anti-aliased outskirts of the ring also reach into this layer.
    left("306 269 343 269 343 326 332 332 305 333")
    // Lower silver arcs. Preserve the warm inner outline of the hair loop.
    left("332 273 369 273 369 281 365 283 360 287 354 292 348 297 337 299")
    left("335 296 348 297 346.7 304 346.5 313 347.3 318 350 321 355 325.4 346 327.6 334 332")
    left("355.8 303 356.9 296 359.2 292.6 367 291.8 381 303 384 312.5 379 314.6 374 316 366 317 361 316.2")
    left("356 342 360 337.5 365 336.1 379.6 336 379 339 377.5 341 366 343.5 356 343.5")
    // Inside and outside of the two gold arcs on the offering side.
    right("617 308 627 308 627 322 621 321.8 616.5 319.8")
    right("627 321 650 322 650 345 645 341 641 337 635 332 629 327")
    right("620 334 624 333.9 629 336.3 632.3 339 636 343.7 636 350 630 352 626.6 345.2 623 339.6")
    right("606 337.5 612 341.7 617 346.8 621 354.2 621 369 614.5 370.4 607 357")
    // Gold trim at the sleeve belongs to the sleeve. Only its backing
    // between the upper edge and this strand belongs to the ring.
    matte("OfferSleeve",536,288,"604.5 336 610 340 614 345 614 356.5 607 351 606.5 344")

    return pre.copy(atlas=a.copy(pages=listOf(AtlasPage(page))))
}

suspend fun main(args:Array<String>) {
    val work=Path.of(args[1])
    val dest=Files.createDirectories(work.resolve("Clean"))
    val source=ImageIO.read(Path.of(args[2]).toFile())
    ProjectRepository(writeHeadCache=false).open(Path.of(args[0])).use { repo ->
        val doc=repo.history.head().snapshot
        val idle=doc.rigEdits.motionClips.single{it.name=="AdventureIdle"}
        check(idle.loop && idle.duration==6f)
        val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
        val layers=pre.rig.layerIdByDrawableId
        val actor=layers.filterValues{it!="Halo"}.keys
        check(actor.size==39)
        val masked=maskedRig(pre,source)
        val ir=RigIrCompiler.compile(masked)
        check(ir.meshes.size==40 && ir.textures.uvsAddressPages)
        val renderer=IrFrameRenderer.open(ir,false)
        val spec=FrameSpec(0f,0f,1024f,1024f,1024,1024)
        var count=0;var lo=100000; var hi=0
        try {
            val begin=MotionClips.sampleAll(idle,0.0).mapKeys{it.key.raw}
            val end=idle.curves.associate{it.parameterId to it.keys.last().value}
            check(renderer.render(begin,0f,spec,actor).argb.copyOf().contentEquals(renderer.render(end,0f,spec,actor).argb))
            val im=BufferedImage(1024,1024,BufferedImage.TYPE_INT_ARGB)
            for(tick in 0 until 360 step 5){
                val p=MotionClips.sampleAll(idle,tick/60.0).mapKeys{it.key.raw}
                val cur=renderer.render(p,0f,spec,actor).argb
                val before=ImageIO.read(work.resolve("Body/$tick.png").toFile()).getRGB(0,0,1024,1024,null,0,1024)
                var edits=0
                for(i in cur.indices)if(cur[i]!=before[i]){
                    val x=i%1024;val y=i/1024
                    check((x in 300..466 && y in 188..380)||(x in 570..690 && y in 265..403)){"Outside hair at $tick: $x,$y"}
                    edits++
                }
                check(edits in 450..3600){"Matte did not bind at $tick ($edits)"}
                count++;lo=minOf(lo,edits);hi=maxOf(hi,edits)
                im.setRGB(0,0,1024,1024,cur,0,1024)
                check(ImageIO.write(im,"png",dest.resolve("$tick.png").toFile()))
                if(tick%90==0)println("P02 $tick: $edits")
            }
        }finally{renderer.close()}
        val line="P02 / AdventureIdle: $count poses, changed $lo..$hi pixels per pose, only in the two lock regions. End keys match."
        Files.writeString(work.resolve("Split.txt"),line)
        println(line)
    }
}
