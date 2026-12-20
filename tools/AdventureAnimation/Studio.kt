import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.history.WorkspaceHistoryTree
import io.github.psd2live.format.compile.FrameSpec
import io.github.psd2live.format.eval.IrDeformationEvaluator
import kotlinx.serialization.json.*
import java.awt.image.BufferedImage
import java.io.ByteArrayOutputStream
import javax.imageio.ImageIO
import java.security.MessageDigest
import kotlin.math.*
import io.github.psd2live.project.*
import io.github.psd2live.core.*
import kotlinx.coroutines.runBlocking
import java.nio.file.*
import java.util.prefs.AbstractPreferences
import java.util.prefs.PreferencesFactory

// Headless rendering never touches the interactive editor's preference store.
class BuildPreferences : PreferencesFactory {
    private class Node(up:Node?, name:String) : AbstractPreferences(up,name) {
        val values=mutableMapOf<String,String>()
        override fun putSpi(key:String,value:String){values[key]=value}
        override fun getSpi(key:String)=values[key]
        override fun removeSpi(key:String){values.remove(key)}
        override fun childSpi(name:String)=Node(this,name)
        override fun childrenNamesSpi()=emptyArray<String>()
        override fun keysSpi()=values.keys.toTypedArray()
        override fun removeNodeSpi()=Unit
        override fun syncSpi()=Unit
        override fun flushSpi()=Unit
    }
    private val memory=Node(null,"")
    override fun userRoot():AbstractPreferences=memory
    override fun systemRoot():AbstractPreferences=memory
}

internal fun sha(file:Path)=MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(file)).joinToString(""){"%02x".format(it)}
internal fun png(frame:BufferedImage,file:Path){
    Files.createDirectories(file.parent)
    check(ImageIO.write(frame,"png",file.toFile()))
}
internal fun image(data:IntArray,w:Int,h:Int)=BufferedImage(w,h,BufferedImage.TYPE_INT_ARGB).apply{setRGB(0,0,w,h,data,0,w)}
internal class Studio(args:Array<String>){
    val task=args[0]
    val art=Path.of(args[1])
    val dest=Path.of(args[2])
    val work=Path.of(args[3])
    val script=Path.of(args[4])
    val plan=Json.parseToJsonElement(Files.readString(script.resolve("Wuna.json"))).jsonObject
    val shots=plan.getValue("actions").jsonArray.map{Shot(it.jsonObject)}
    val model=dest.resolve("model/Wuna.psd2live")
    val source=art.resolve("model/"+plan.string("source")+".psd2live")
    val psd=art.resolve("model/"+plan.string("source")+".psd")
    init{
        require(task in setOf("Draft","Create","Render","Verify"))
        require(shots.map{it.state}==listOf("Idle","Attack","Skill","Hit","Defend"))
        require(shots.map{it.count}==listOf(72,6,8,3,4) && shots.all{it.step==if(it.loop)5 else 3})
        check(sha(source)==plan.string("modelHash")&&sha(psd)==plan.string("psdHash")){"P02 输入已改变，请先复核。"}
    }
    suspend fun create(){
        val repository=ProjectRepository(writeHeadCache=false)
        repository.open(source).use{r->
            val doc=actionRig(r.history.head().snapshot)
            val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
            val clips=doc.rigEdits.motionClips+shots.filterNot{it.loop}.map{it.build(pre)}
            val edited=doc.copy(rigEdits=doc.rigEdits.copy(motionClips=clips))
            val revision=WorkspaceRevisions.of(edited)
            val tree=WorkspaceHistoryTree(edited,revision,revision)
            val store=WorkspaceStore(work.resolve("history"))
            store.persistHistory("Wuna",tree.state())
            val ir=RigIrCompiler.compile(pre)
            val engine=IrFrameRenderer.open(ir,false)
            val thumb=try{
                val raw=engine.render(emptyMap(),0f,FrameSpec.canvas(ir,480),null)
                ByteArrayOutputStream().also{ImageIO.write(image(raw.argb,raw.width,raw.height),"png",it)}.toByteArray()
            }finally{engine.close()}
            Files.createDirectories(model.parent)
            repository.save(ProjectSaveCapture("Wuna",tree.state(),JsonObject(emptyMap()),psd,store,thumbnail=thumb),model)
        }
    }
    suspend fun run(){
        if(task in setOf("Create","Draft"))create()
        checkEmbedded()
        ProjectRepository(writeHeadCache=false).open(model).use{r->
            val doc=r.history.head().snapshot
            val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
            val rig=pre.rig
            val ir=RigIrCompiler.compile(pre)
            val clips=doc.rigEdits.motionClips
            println("Reopened: ${rig.puppet.drawables.size} layers, ${doc.rigEdits.skeleton?.bones?.size} bones, ${rig.puppet.parameters.size} parameters, clips "+clips.map{it.name})
            check(clips.map{it.name}.sorted()==shots.map{it.clip}.sorted())
            check(doc.rigEdits.skeleton?.bones?.size==32 && rig.puppet.parameters.size==60 && rig.puppet.drawables.size==40)
            val renderer=IrFrameRenderer.open(ir,false)
            val board=BufferedImage(4*272,6*296,BufferedImage.TYPE_INT_RGB)
            val paint=board.createGraphics()
            paint.color=java.awt.Color(0x203242);paint.fillRect(0,0,board.width,board.height)
            paint.setRenderingHint(java.awt.RenderingHints.KEY_INTERPOLATION,java.awt.RenderingHints.VALUE_INTERPOLATION_BILINEAR)
            val anchorData=mutableListOf("action,frame,lotusX,lotusY,palmX,palmY,browX,browY,chestX,chestY")
            val meshData=mutableListOf("action,layer,minimumSignedAreaRatio")
            var n=0
            var feet:IntArray?=null
            try{
                val base=IrDeformationEvaluator.evaluate(ir,emptyMap()).worldPositions
                for(shot in shots){
                    val clip=clips.single{it.name==shot.clip}
                    check(clip.loop==shot.loop && abs(clip.duration*rate-shot.length)<.001)
                    if(shot.loop){
                        val first=clip.curves.associate{it.parameterId to it.keys.first().value}
                        val last=clip.curves.associate{it.parameterId to it.keys.last().value}
                        val a=renderer.render(first,0f,camera,null).argb.copyOf()
                        check(a.contentEquals(renderer.render(last,0f,camera,null).argb)){"Non-matching loop keys"}
                    }
                    val mins=mutableMapOf<String,Float>()
                    val unique=mutableSetOf<Int>()
                    for(tick in 0..shot.length){
                        val pose=MotionClips.sampleAll(clip,tick/rate.toDouble()).mapKeys{it.key.raw}
                        val positions=IrDeformationEvaluator.evaluate(ir,pose).worldPositions
                        for(m in rig.puppet.drawables){
                            val id=m.id.raw;val idx=m.mesh!!.indices
                            val orig=base.getValue(id);val q=positions.getValue(id)
                            var low=Float.POSITIVE_INFINITY
                            for(i in idx.indices step 3){
                                val a=2*idx[i];val b=2*idx[i+1];val c=2*idx[i+2]
                                fun area(v:FloatArray)=(v[b]-v[a])*(v[c+1]-v[a+1])-(v[b+1]-v[a+1])*(v[c]-v[a])
                                val norm=area(orig)
                                if(abs(norm)>1e-5)low=min(low,area(q)/norm)
                            }
                            val name=rig.layerIdByDrawableId.getValue(id)
                            check(low.isFinite() && low>0){"${shot.state} tick $tick: $name mesh folded ($low)"}
                            if(low<(mins[name]?:Float.POSITIVE_INFINITY))mins[name]=low
                        }
                        if(tick%shot.step!=0||tick==shot.length)continue
                        fun point(layer:String,x:Int,y:Int):String{
                            val m=rig.puppet.drawables.single{rig.layerIdByDrawableId[it.id.raw]==layer}
                            val ref=base.getValue(m.id.raw);val v=positions.getValue(m.id.raw)
                            val j=(ref.indices step 2).minBy{hypot(ref[it]-x,ref[it+1]+y)}
                            return "%.3f,%.3f".format(v[j],-v[j+1])
                        }
                        anchorData+=listOf(shot.state,tick/shot.step,point("Lotus",748,317),point("OfferHand",742,380),point("Head",515,205),point("Bodice",510,353)).joinToString(",")
                        val pixels=renderer.render(pose,0f,camera,null).argb
                        if(!shot.loop||tick==0) {
                            paint.drawImage(image(pixels,1024,1024),(n%4)*272+8,(n/4)*296,256,256,null)
                            paint.color=java.awt.Color(0xffdfad)
                            paint.font=java.awt.Font("Georgia",0,16)
                            paint.drawString("%s   %02d".format(shot.state,tick/shot.step+1),(n%4)*272+95,(n/4)*296+275)
                            n++
                        }
                        val frame=tick/shot.step
                        val reduced=sprite(pixels)
                        val boots=reduced.copyOfRange(384*294,reduced.size)
                        if(feet==null)feet=boots
                        check(boots.contentEquals(feet)){"Boots moved ${shot.state} $frame"}
                        check(unique.add(reduced.contentHashCode())){"Repeated pose in ${shot.state} $frame"}
                        saveOrCompare(pixels,1024,"raw/${shot.state}/$frame.png")
                        saveOrCompare(reduced,384,"body/${shot.state}/frame_%04d.png".format(frame+1))
                    }
                    for((layer,ratio) in mins)meshData+=listOf(shot.state,layer,ratio).joinToString(",")
                    println(shot.state+": "+unique.size+" distinct frames, minimum triangle ratio "+mins.values.min())
                }
                for((file,rows) in listOf("Anchors.csv" to anchorData,"Meshes.csv" to meshData)){
                    if(task=="Verify")check(Files.readAllLines(dest.resolve(file))==rows){"Changed $file"}
                    else Files.write(dest.resolve(file),rows)
                }
                if(task!="Verify")png(board,dest.resolve("Board.png"))
            }finally{paint.dispose();renderer.close()}
        }
    }
}
fun main(args:Array<String>)=runBlocking<Unit>{
    java.util.Locale.setDefault(java.util.Locale.ROOT)
    val studio=Studio(args)
    studio.run()
    studio.checkIdle()
}
