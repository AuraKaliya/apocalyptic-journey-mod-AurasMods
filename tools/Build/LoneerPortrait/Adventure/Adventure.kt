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


internal val name=root.fileName.toString()
private suspend fun build(){
    val width=1024;val height=1024
    val ox=0;val oy=0
    val p=Light.layers(character())
    check(p.map{it.id}.distinct().size==p.size)
    savePlates(p,name)
    val a=art(p,width,height)
    val d=base(a)
    Files.createDirectories(output)
    val psd=output.resolve(name+".psd")
    println("Source "+name+" "+width+"x"+height+" layers="+a.layers.size)
    val model=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(d)
    val rig=model.rig
    fun label(m:Drawable)=rig.layerIdByDrawableId.getValue(m.id.raw)
    val platesById=p.associateBy{it.id}
    val weights=linkedMapOf<String,SkeletonWeightMap>()
    val soft=mutableMapOf<String,List<Map<Int,Float>>>()
    val bindings=Array(joints.size){mutableListOf<String>()}

    val sliders=controls
    val curves=animation()
    val deformers=listOf<Deformer>(bodyMotion())
    val draw=rig.puppet.drawables.map{m->
        val layer=label(m)
        val plate=platesById.getValue(layer)
        val carrier=Light.carrier(layer)
        val pitch=when(carrier){
            "OfferHand","FreeHand","Star","HandFront","HandBack","Charm","HighHand","LowHand","Knot"->4
            "Watch","Chain"->5
            "Veil"->8
            "Head"->4
            "FootLeft","FootRight"->15
            else->7
        }
        val (nx,ny)=when{
            layer.startsWith("EyeIris")->1 to 1
            layer.startsWith("Eye")->28 to 1
            else->max(3,plate.w/pitch) to max(3,plate.h/pitch)
        }
        val mesh=regular(plate,m.mesh!!,nx,ny)
        val flat=m.copy(mesh=mesh,geometryGrid=null,blendShapes=emptyList())
        val id=m.id.raw
        val positions=mesh.positions
        val rows=List(positions.size/2){i->paint(Light.carrier(layer),positions[i*2]-ox,positions[i*2+1]-oy)}
        soft[layer]=rows
        val groups=rows.flatMap{it.keys}.distinct().map{k->
           bindings[k]+=id
           Group(joints[k].id,id,"bone",Floats.wrap(FloatArray(rows.size){i->rows[i][k]?:0f}))
        }
        weights[id]=SkeletonWeightMap.fromBoneGroups(positions.toList(),mesh.indices.toList(),id,groups)
        flat
    }
    val bones=joints.mapIndexed{i,j->
        require(bindings[i].isNotEmpty()){j.id}
        val maxTurn=j.range
       SkeletonBone(j.id,j.name,joints.getOrNull(j.parent)?.id,BoneRole.CUSTOM,
          headX=(ox+j.x).toFloat(),headY=(oy+j.y).toFloat(),tailX=(ox+j.tx).toFloat(),tailY=(oy+j.ty).toFloat(),
          drawableIds=bindings[i],minAngle=-maxTurn,maxAngle=maxTurn,parameterOverride="Param"+j.id)
    }
    val sk=SkeletonSpec(bones=bones,manualWeights=weights,attachment=BoneAttachment.DeformerAnchor("DBreath"),
        sampling=SkeletonSampling(tolerancePx=.5f,minimumStepDegrees=5f,maxMeshKeyforms=600,jointMeshSegments=8),rigPoses=false)
    val plain=rig.puppet.copy(drawables=draw,parameters=sliders,deformers=deformers,parameterTree=group(sliders),parameterLinks=emptyList())
    println("Skinning "+weights.size+" surfaces")
    val animated=SkeletonRig.apply(plain,sk,Bounds(0f,0f,width.toFloat(),height.toFloat()),lockedTopology=draw.mapTo(mutableSetOf()){it.id.raw})
    println("Bound "+animated.deformers.size+" deformers "+animated.parameters.size+" params")
    val orig=draw.associateBy{label(it)}
    val active=animated.deformers.map{it.id.raw}.toSet()
    val finished=animated.copy(parameterTree=nativeTree(animated.parameters),glues=emptyList(),
        drawables=animated.drawables.map{m->
            val id=label(m)
            val raw=orig.getValue(id)
            val binding=if(id.startsWith("Orbit"))id else Light.carrier(id)
            bindPart(id,m,raw.mesh!!,{orig.getValue(it)}) {
                ClothBinding.bind(binding,m,raw.mesh!!,soft.getValue(id),joints,bones,active,ox,oy)
            }
        })
    val expected=finished.parameters.associateBy{it.id.raw}
    check(expected.keys==curves.map{it.parameterId}.toSet()){"Parameters "+expected.keys+" Curves "+curves.map{it.parameterId}}
    for(c in curves){
        val p=expected.getValue(c.parameterId)
        check(c.keys.all{it.value in p.min..p.max}){"Out of bounds: "+c.parameterId+" "+c.keys.minOf{it.value}+".."+c.keys.maxOf{it.value}}
    }
    Files.createDirectories(root.resolve("preview"))
    val authored=rig.copy(puppet=finished,unbound=null)
    val checkpoint=RigCheckpoint.encode(AuthoredRig(authored, emptyList()),requireNotNull(model.sources.bindingKey))
    val clip=MotionClip("AdventureIdle","AdventureIdle",loop=true,duration=seconds,fps=60f,fadeIn=0f,fadeOut=0f,curves=curves)
    val doc=d.copy(rigEdits=RigEditOverlay(skeleton=sk,authoringJournal=listOf(checkpoint),motionClips=listOf(clip)),settings=WorkspaceSettingsCodec.encode(setup(false)))
    val revision=WorkspaceRevisions.of(doc)
    val tree=WorkspaceHistoryTree(doc,revision,revision)
    val store=WorkspaceStore(scratch.resolve(name+"Store"))
    store.persistHistory(name,tree.state())
    val path=output.resolve(name+".psd2live")
    val preview=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
    Files.write(psd,Photoshop.encode(doc.source,preview,root.resolve("preview/"+name+"-Source.png")))
    val thumbnail=thumb(preview)
    ProjectRepository(writeHeadCache=false).save(ProjectSaveCapture(name,tree.state(),JsonObject(emptyMap()),psd,store,thumbnail=thumbnail),path)
    println("Saved "+path+" "+Files.size(path))
}

fun main(args:Array<String>)=runBlocking<Unit>{
    when(val mode=args.first()){
        "layers"->savePlates(Light.layers(character()),"../build/plates")
        "make"->build()
        else->verify(mode)
    }
}
