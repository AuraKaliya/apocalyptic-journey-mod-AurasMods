import io.github.psd2live.document.*
import io.github.psd2live.document.art.*
import io.github.psd2live.project.*
import io.github.psd2live.history.WorkspaceHistoryTree
import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.core.AuthoredRig
import io.github.psd2live.core.RigCheckpoint
import io.github.psd2live.core.SkeletonRig
import io.github.psd2live.rig.model.*
import io.github.psd2live.algorithms.motion.*
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.*
import java.nio.file.*
import java.io.*
import java.awt.image.BufferedImage
import javax.imageio.ImageIO
import kotlin.math.*
import io.github.psd2live.format.model.Floats
import io.github.psd2live.format.model.VertexGroup as Group
import io.github.psd2live.core.IrFrameRenderer
import io.github.psd2live.core.RigIrCompiler
import io.github.psd2live.core.MotionClips
import io.github.psd2live.core.RigPreviewModel
import io.github.psd2live.format.compile.FrameSpec
import java.awt.RenderingHints
import io.github.psd2live.document.Side

import io.github.psd2live.format.compile.ExportOptions
import io.github.psd2live.targets.cubism.Moc3Target
internal data class Plate(val id:String,val x:Int,val y:Int,val w:Int,val h:Int,val rgba:ByteArray)
internal fun art(plates:List<Plate>,w:Int,h:Int): WorkspaceSourceArt {
   val layers=plates.reversed().mapIndexed { i,p->WorkspaceSourceLayer(LayerId(p.id),p.id,"",SourceLayerKind.Raster,true,
       i,LayerBounds(p.x,p.y,p.w,p.h),1f,false,LayerBlend.Normal,ChannelMask.ALL,LayerRaster(p.w,p.h,p.rgba),null,null,false)}
   return WorkspaceSourceArt(w,h,layers,emptyList())
}
internal fun setup(mesh:Boolean)=PipelineConfig(meshOnly=mesh,generateDeformers=!mesh,generatePhysics=false,motionBasic=false,
    motionIdle=false,motionBlink=false,motionNod=false,motionShake=false,motionSkeleton=false,exportMotions=true,
    meshSpacing=13,meshInteriorDensity=18f,alphaThreshold=2,seeThroughBrows=false,seeThroughEyes=false)
internal fun base(a:WorkspaceSourceArt)=WorkspaceDocument(a,emptyMap(),emptySet(),emptyMap(),emptyMap(),RigEditOverlay.Empty,
       settings=WorkspaceSettingsCodec.encode(setup(true)))
internal fun group(ids:List<Parameter>)=ids.map{ParameterNode.Param(it.id)}
internal fun ctrl(id:String,name:String,lo:Float=-1f,hi:Float=1f,neutral:Float=0f)=Parameter(ParameterId(id),name,lo,hi,neutral)
internal fun thumb(pre:RigPreviewModel):ByteArray{
    val ir=RigIrCompiler.compile(pre)
    val spec=FrameSpec.canvas(ir,480)
    val render=IrFrameRenderer.open(ir,false)
    val r=render.render(emptyMap(),0f,spec,null)
    val img=BufferedImage(r.width,r.height,BufferedImage.TYPE_INT_ARGB)
    img.setRGB(0,0,r.width,r.height,r.argb,0,r.width)
    render.close()
    return ByteArrayOutputStream().also{ImageIO.write(img,"png",it)}.toByteArray()
}

internal fun regular(p:Plate,orig:DrawableMesh,nx:Int,ny:Int):DrawableMesh{
    val count=(nx+1)*(ny+1)
    val pos=FloatArray(count*2)
    val uv=FloatArray(count*2)
    val ix=IntArray(6*nx*ny)
    val old=orig.positions
    val src=orig.uvs
    fun slope(axis:Int):Float{
        val idx=(axis until old.size step 2).maxBy{abs(old[it]-old[axis])}
        return (src[idx]-src[axis])/(old[idx]-old[axis])
    }
    val sx=slope(0);val sy=slope(1)
    check(sx.isFinite() && sy.isFinite() && sx>0 && sy>0)
    for(j in 0..ny)for(i in 0..nx){
        val k=j*(nx+1)+i
        pos[2*k]=p.x+i*p.w.toFloat()/nx
        pos[2*k+1]=p.y+j*p.h.toFloat()/ny
        uv[2*k]=src[0]+(pos[2*k]-old[0])*sx
        uv[2*k+1]=src[1]+(pos[2*k+1]-old[1])*sy
        if(j<ny&&i<nx){
            val a=k+nx+1
            intArrayOf(k,a,k+1,k+1,a,a+1).copyInto(ix,(j*nx+i)*6)
        }
    }
    return DrawableMesh(pos,uv,ix)
}


// Positions are normalized in the original painting. The support surface, paws and
// lower cut of the counter stay fixed even when the ears, hat or wing follow through.
private data class Pose(val neck:Double,val floor:Double,val tipX:Double,val tipY:Double,val phase:Int)
private val poses=mapOf(
    "Olimya" to Pose(.40,.97,.80,.66,1), "Raven" to Pose(.46,.87,.20,.68,2),
    "ChestCat" to Pose(.41,.72,.88,.47,3), "Nightmare" to Pose(.51,.91,.62,.14,4),
    "MageCat" to Pose(.56,.90,.79,.37,5), "Krisna" to Pose(.36,.86,.80,.68,2),
    "Dusk" to Pose(.54,.87,.83,.72,4), "ClayDoll" to Pose(.48,.92,.20,.53,1),
    "SandroneCat" to Pose(.47,.92,.84,.66,3))
private fun smooth(x:Double):Double = x.coerceIn(0.0,1.0).let{it*it*(3-2*it)}
private fun load(path:Path,shop:Boolean):Plate{
    val source=ImageIO.read(path.toFile())
    val h=if(shop)1350 else 448
    val w=(source.width.toDouble()*h/source.height).roundToInt()
    val canvas=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB_PRE)
    val g=canvas.createGraphics()
    g.setRenderingHint(RenderingHints.KEY_INTERPOLATION,RenderingHints.VALUE_INTERPOLATION_BICUBIC)
    g.drawImage(source,0,0,w,h,null)
    g.dispose()
    val pixels=canvas.getRGB(0,0,w,h,null,0,w)
    val bytes=ByteArray(w*h*4)
    for((i,c) in pixels.withIndex()){
        bytes[4*i]=(c ushr 16).toByte()
        bytes[4*i+1]=(c ushr 8).toByte()
        bytes[4*i+2]=c.toByte()
        bytes[4*i+3]=(c ushr 24).toByte()
    }
    return Plate("Portrait",0,0,w,h,bytes)
}
// Author the two hanging props in their own local frames. The rim of the coin
// touches the tip of the index finger, so the cut follows its tilted ellipse.
private fun counterLayers(body:Plate):List<Plate>{
    fun lift(name:String,x:Int,y:Int,w:Int,h:Int,inside:(Double,Double)->Boolean):Plate{
        val pixels=ByteArray(w*h*4)
        for(j in 0 until h)for(i in 0 until w){
            val start=((j+y)*body.w+i+x)*4
            if(!inside((x+i+.5)/1.5,(y+j+.5)/1.5))continue
            body.rgba.copyInto(pixels,(j*w+i)*4,start,start+4)
            body.rgba[start+3]=0
        }
        return Plate(name,x,y,w,h,pixels)
    }
    val coin=lift("Coin",87,373,94,100){x,y->
        val a=x-89;val b=y-281
        ((a-b)/42).pow(2)+((a+b)/21).pow(2)<1.0
    }
    val star=lift("Pendant",711,212,94,104){_,_->true}
    return listOf(body,coin,star)
}

private fun animate(m:Drawable,p:Plate,name:String,params:List<Parameter>,artwork:Plate):Drawable{
    val spec=poses.getValue(name)
    val shop=name=="Olimya"
    val prop=p!==artwork
    val mesh=regular(p,m.mesh!!,if(prop)6 else if(shop)58 else 30,if(prop)6 else if(shop)80 else 36)
    val xy=mesh.positions
    val keys=floatArrayOf(-1f,0f,1f)
    val shapes=params.map {param->
        val delta=FloatArray(xy.size)
        for(i in xy.indices step 2){
            val x=xy[i].toDouble()/artwork.w; val y=xy[i+1].toDouble()/artwork.h
            val body=smooth((spec.floor-y)/.35)
            val head=smooth((spec.neck+.09-y)/.22)
            fun zone(cx:Double,cy:Double,rx:Double,ry:Double)=
                smooth(1.0-((x-cx)/rx).pow(2)-((y-cy)/ry).pow(2))
            val scale=if(shop).58 else 1.0
            val (dx,dy)=when(param.id.raw){
                "ParamBreath" -> .023*(x-.5)*body*(1-head) to -.011*body*(1-.48*head)
                "ParamTurn" -> ((spec.neck-y)*.041+.004)*head to (x-.50)*.021*head
                "ParamFollow" -> when(p.id){
                    "Pendant"-> .38*(y-.157) to -.16*(x-.842)
                    else->zone(spec.tipX,spec.tipY,.29,.27).let{.019*it to -.014*it}
                }
                "ParamWave" -> when(name){
                    "Nightmare"-> .030*body*sin(8.0*y) to .015*head*(x-.5)
                    "ClayDoll"-> .008*sin(y*6) to -.016
                    "ChestCat"-> .01*body*sin(6*y) to .018*zone(.85,.53,.18,.21)
                    "Dusk"-> .023*zone(.76,.18,.29,.23) to -.016*zone(.22,.31,.25,.22)
                    "Krisna"-> -.013*zone(.18,.64,.26,.28) to .012*zone(.23,.63,.24,.22)
                    "MageCat"-> -.014*zone(.75,.16,.34,.23) to -.012*zone(.79,.75,.21,.24)
                    "SandroneCat"-> .013*zone(.32,.20,.23,.22) to -.013*zone(.27,.22,.28,.19)
                    else-> .011*body*sin(6.0*y) to .007*head*(x-.5)
                }
                "ParamAttentionX" -> .013*head to .009*(x-.5)*head
                "ParamAttentionY" -> .004*(x-.5)*head to -.010*head
                "ParamOffer" -> if(p.id=="Coin") .024-(x-.148)*.56 to -.090+.135*(x-.148)
                    else zone(.115,.39,.092,.12).let{.005*it to -.010*it}
                else -> error(param.id.raw)
            }
            delta[i]=(artwork.w*dx*scale).toFloat()
            delta[i+1]=(artwork.h*dy*scale).toFloat()
        }
        val forms=keys.map{v->MeshForm(positionDeltas=FloatArray(delta.size){delta[it]*v},drawOrder=m.drawOrder,
            opacity=1f,multiplyColor=m.multiplyColor,screenColor=m.screenColor)}
        BlendShapeBinding(param.id,keys,1,forms)
    }
    return m.copy(mesh=mesh,geometryGrid=null,blendShapes=shapes)
}
private suspend fun export(name:String,source:Path,editor:Path,work:Path,out:Path){
    println("Rig $name")
    val shop=name=="Olimya"
    val p=load(source.resolve("$name.png"),shop)
    val layers=if(shop)counterLayers(p) else listOf(p)
    val d=base(art(layers,p.w,p.h))
    val builder=WorkspacePreviewBuilder(deferRuntimeBundles=true)
    val model=builder.build(d)
    val rig=model.rig
    val labels=linkedMapOf("Breath" to "呼吸","Turn" to "侧首","Follow" to "末端摆动","Wave" to "重心")
    if(shop) labels.putAll(mapOf("AttentionX" to "向左右看","AttentionY" to "抬头","Offer" to "抛金币"))
    val params=labels.map{ctrl("Param"+it.key,it.value)}
    val idle=params.take(4).mapIndexed{j,param->
        val keys=(0..96).map{k->
            val t=(k%96)*2*PI/96.0
            val phase=poses.getValue(name).phase*.37
            val v=when(j){
                0->sin(t*2+phase)
                1->.64*sin(t+phase)+.26*sin(t*3)
                2->.52*sin(t*2+phase-.81)+.38*sin(t*3-.5)
                else->.63*sin(t-.4)
            }
            MotionKey(k/16f,v.toFloat(),MotionInterpolation.LINEAR)
        }
        MotionCurve(param.id.raw,keys)
    }
    val clip=MotionClip("Idle","Idle",loop=true,duration=6f,fps=32f,fadeIn=0f,fadeOut=0f,curves=idle)
    val puppet=rig.puppet.copy(drawables=rig.puppet.drawables.map{m->
        val layer=layers.single{it.id==rig.layerIdByDrawableId.getValue(m.id.raw)}
        animate(m,layer,name,params,p)
    },
        parameters=params,deformers=emptyList(),parameterTree=group(params),parameterLinks=emptyList())
    val checkpoint=RigCheckpoint.encode(AuthoredRig(rig.copy(puppet=puppet,unbound=null),emptyList()),requireNotNull(model.sources.bindingKey))
    val doc=d.copy(rigEdits=RigEditOverlay(authoringJournal=listOf(checkpoint),motionClips=listOf(clip)),
        settings=WorkspaceSettingsCodec.encode(setup(false)))
    val revision=WorkspaceRevisions.of(doc)
    val tree=WorkspaceHistoryTree(doc,revision,revision)
    val store=WorkspaceStore(work.resolve(name+"Store"))
    store.persistHistory(name,tree.state())
    val working=builder.build(doc)
    val psd=editor.resolve("$name.psd")
    Files.write(psd,Photoshop.encode(doc.source,working))
    val path=editor.resolve("$name.psd2live")
    val repository=ProjectRepository(writeHeadCache=false)
    repository.save(ProjectSaveCapture(name,tree.state(),JsonObject(emptyMap()),psd,store,thumbnail=thumb(working)),path)
    repository.open(path).use { project->
        val saved=project.history.head().snapshot
        val preview=builder.build(saved)
        val ir=RigIrCompiler.compile(preview)
        check(preview.rig.puppet.parameters.size==params.size)
        // All sliders in this stage drive additive mesh shapes. Cubism ignores those
        // bindings unless the corresponding MOC parameters use the blend-shape type.
        val sliders=ir.meshes.flatMap { mesh->mesh.shapes.map { it.parameter } }.toSet()
        check(sliders==ir.parameters.map{it.id}.toSet())
        val runtime=ir.copy(parameters=ir.parameters.map{it.copy(blend=true)})
        val bundle=Moc3Target.bundle(runtime,ExportOptions(name, emptyMap(),emptyMap()))
        fun file(key:String)=bundle.files.single{it.name.substringAfterLast('/')==key}.bytes
        check(bundle.files.count{it.name.endsWith(".png")}==1)
        Files.createDirectories(out)
        Files.write(out.resolve("Rig.moc3"),file("$name.moc3"))
        Files.write(out.resolve("Atlas.png"),file("texture_00.png"))
        Files.write(out.resolve("Idle.motion3.json"),bundle.files.single{it.name.endsWith(".motion3.json")}.bytes)
        Files.writeString(out.resolve("Model.model3.json"),"""{"Version":3,"FileReferences":{"Moc":"Rig.moc3","Textures":["Atlas.png"],"Motions":{"Idle":[{"File":"Idle.motion3.json"}]}}}"""+"\n")
        val renderer=IrFrameRenderer.open(ir,false)
        try{
            val spec=FrameSpec(0f,0f,ir.canvas.width,ir.canvas.height,p.w,p.h)
            for((index,time) in listOf(0.0,1.5,3.0,4.5,6.0).withIndex()){
                val frame=renderer.render(MotionClips.sampleAll(clip,time).mapKeys{it.key.raw},0f,spec,null)
                val image=BufferedImage(p.w,p.h,BufferedImage.TYPE_INT_ARGB)
                check(frame.argb.count{(it ushr 24)>48}>p.w*p.h*.07)
                image.setRGB(0,0,p.w,p.h,frame.argb,0,p.w)
                ImageIO.write(image,"png",work.resolve("$name-$index.png").toFile())
            }
            if(shop){
                val action=renderer.render(mapOf("ParamOffer" to 1f,"ParamAttentionX" to .85f),0f,spec,null)
                val image=BufferedImage(p.w,p.h,BufferedImage.TYPE_INT_ARGB)
                image.setRGB(0,0,p.w,p.h,action.argb,0,p.w)
                ImageIO.write(image,"png",work.resolve("$name-Offer.png").toFile())
            }
            check(Files.mismatch(work.resolve("$name-0.png"),work.resolve("$name-4.png"))<0)
            check(Files.mismatch(work.resolve("$name-0.png"),work.resolve("$name-2.png"))>=0)
            Files.copy(work.resolve("$name-0.png"),out.resolve("Poster.png"),StandardCopyOption.REPLACE_EXISTING)
        }finally{renderer.close()}
    }
}
fun main(args:Array<String>)=runBlocking<Unit>{
    val editor=Files.createDirectories(Path.of(args[1]))
    for(name in args.drop(4))export(name,Path.of(args[0]),editor,Path.of(args[2]),Path.of(args[3]).resolve(name))
}
