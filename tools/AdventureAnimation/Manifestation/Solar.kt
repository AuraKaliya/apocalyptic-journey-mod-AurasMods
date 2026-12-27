import io.github.psd2live.application.WorkspacePreviewBuilder
import io.github.psd2live.history.WorkspaceHistoryTree
import io.github.psd2live.format.eval.IrDeformationEvaluator
import io.github.psd2live.algorithms.motion.*
import io.github.psd2live.project.*
import io.github.psd2live.core.*
import io.github.psd2live.rig.model.*
import kotlinx.serialization.json.JsonObject
import kotlinx.coroutines.runBlocking
import java.nio.file.*
import java.io.ByteArrayOutputStream
import java.util.zip.ZipFile
import javax.imageio.ImageIO
import kotlin.math.*

private const val ticks=720
private fun ease(lo:Double,hi:Double,t:Double)=((t-lo)/(hi-lo)).coerceIn(0.0,1.0).let{it*it*(3-2*it)}
private fun pulse(t:Double,a:Double,b:Double,c:Double,d:Double)=ease(a,b,t)*ease(d,c,t)
private val control=listOf("RiseL" to "腾空 · 前靴","RiseR" to "腾空 · 后靴","Eclipse" to "让出日轮","Gold" to "受光 · 金辉")
    .map{(k,n)->Parameter(ParameterId("Param"+k),n,0f,1f,0f)}

// P02 has two world-space support chains. Rotate each thigh and shin about
// its actual joint, then point each boot, including the ankle overlap.
private fun suspension(m:Drawable,left:Boolean):BlendShapeBinding<MeshForm>{
    val keys=FloatArray(11){it*.1f}
    val p=m.mesh!!.positions
    val forms=keys.map{u->
        val delta=FloatArray(p.size)
        for(j in p.indices step 2){
            val origX=p[j].toDouble();val origY=p[j+1].toDouble()
            var x=origX;var y=origY
            fun rotate(cx:Double,cy:Double,deg:Double,weight:Double=1.0){
                val a=deg*u*PI/180*weight
                val dx=x-cx;val dy=y-cy
                x=cx+cos(a)*dx-sin(a)*dy
                y=cy+sin(a)*dx+cos(a)*dy
            }
            if(left){
                rotate(449.0,860.0,-24.0,ease(815.0,882.0,origY))
                rotate(455.0,722.0,-11.5,ease(676.0,765.0,origY))
                rotate(455.0,568.0,5.0)
            }else{
                rotate(602.0,861.0,5.0,ease(815.0,880.0,origY))
                rotate(563.0,722.0,15.0,ease(672.0,763.0,origY))
                rotate(535.0,560.0,5.1)
                // The back knee comes forward. Foreshorten the thigh, moving
                // the entire shin and boot with it while leaving their lengths intact.
                y-=u*41*ease(555.0,712.0,origY)
            }
            delta[j]=(x-origX).toFloat()
            delta[j+1]=(y-origY).toFloat()
        }
        MeshForm(delta,m.drawOrder,m.opacity,m.multiplyColor,m.screenColor)
    }
    return BlendShapeBinding(control[if(left)0 else 1].id,keys,0,forms)
}

private fun gild(m:Drawable,name:String):Drawable {
    val halo=name=="Halo"
    val keys=floatArrayOf(0f,1f)
    val color=when{
        name.startsWith("EyeIris")->ColorRgb(.64f,.39f,.025f)
        name.startsWith("Coat")||name=="Bodice"||name=="Skirt"->ColorRgb(.21f,.11f,.044f)
        else->ColorRgb(.17f,.108f,.028f)
    }
    val axis=KeyformAxis(control[if(halo)2 else 3].id,keys)
    val grid=KeyformGrid(listOf(axis),keys.mapIndexed{i,t->
        val v=if(halo)ChannelValue.Scalar(1f-t) else ChannelValue.Color(if(i==0)m.screenColor else color)
        KeyformCell<ChannelValue>(intArrayOf(i),v)
    })
    return m.copy(channelGrids=ChannelGrids(mapOf((if(halo)FormChannel.OPACITY else FormChannel.SCREEN_COLOR) to grid)))
}

private fun floatingRig(doc:WorkspaceDocument):WorkspaceDocument{
    val edits=doc.rigEdits
    val checkpoint=checkNotNull(RigCheckpoint.decode(edits.authoringJournal.single()))
    val rig=checkpoint.authored.rig
    val p=rig.puppet
    val puppet=p.copy(parameters=p.parameters+control,parameterTree=p.parameterTree+control.map{ParameterNode.Param(it.id)},
        drawables=p.drawables.map{m->
            val layer=rig.layerIdByDrawableId.getValue(m.id.raw)
            when{
                layer.startsWith("Boot")||layer.startsWith("Leg") -> m.copy(blendShapes=m.blendShapes+suspension(m,layer.endsWith("Left")))
                layer in setOf("Halo","Bodice","Skirt","HairLeft","HairRight","CoatLeft","CoatRight","IvoryLeft","IvoryRight","SashLeft","SashRight","OfferSleeve","FreeSleeve")||layer.startsWith("EyeIris") -> gild(m,layer)
                else -> m
            }
        })
    val journal=RigCheckpoint.encode(checkpoint.authored.copy(rig=rig.copy(puppet=puppet)),checkpoint.bindingKey)
    return doc.copy(rigEdits=edits.copy(authoringJournal=listOf(journal)))
}

// All poses at t=3.5 and t=9.5 coincide. Both the twelve-second performance
// and the independent six-second sustained idle include the closing key.
private fun pose(t:Double,idle:MotionClip):Map<String,Double>{
    val p=MotionClips.sampleAll(idle,t%6).mapKeys{it.key.raw.removePrefix("Param")}.mapValues{it.value.toDouble()}.toMutableMap()
    val loop=(t-3.5)*PI/3
    val breath=sin(2*loop+.5)
    val a=pulse(t,1.42,2.12,2.35,2.75)
    val b=pulse(t,2.29,2.85,2.91,3.49)
    val c=pulse(t,2.44,3.24,9.56,10.92)
    val f=pulse(t,9.53,9.97,10.07,10.88)
    val w=pulse(t,1.38,1.95,10.34,11.12)
    fun offset(key:String,value:Double){p[key]=(p[key]?:0.0)+value}
    fun steer(key:String,value:Double,weight:Double=w){offset(key,weight*(value-(p[key]?:0.0)))}
    val pause=pulse(t,1.62,1.98,2.6,2.82)+pulse(t,9.74,9.96,10.24,10.52)
    for(id in listOf("EyeLOpen","EyeROpen"))p[id]=p.getValue(id)*(1-pause)
    steer("EyeBallX",.69*a+.10*c)
    steer("EyeBallY",-.5*a+.05*b)
    offset("Head",6.9*a-4.8*b-1.75*c+4.3*f)
    offset("Brow",-.68*a-.35*b+.23*c)
    offset("Lip",-.35*a+.35*c)
    offset("Balance",1.25*a-1.25*b-.45*c+.42*f)
    offset("Waist",2.1*a-2.6*b+.56*c-.79*f)
    offset("Chest",1.6*a-1.4*b-1.3*c+1.3*f)
    steer("Breath",-.55*a+.88*b+c*breath*.75-.64*f)
    steer("OfferUpper",22*a-33*b+c*(-18.0+5*sin(2*loop)) + 10*f)
    steer("OfferElbow",-42*a+12*b+c*(14.5+2.6*sin(3*loop+.4)) -24*f)
    steer("OfferWrist",10*a+13*b+c*(1.5-2*sin(2*loop-.15))+6*f)
    steer("FreeUpper",-12*a+22*b+c*(14+4*cos(2*loop+.25))-5*f)
    steer("FreeElbow",4*a+14*b+c*(7+2.4*sin(2*loop-.5))+6*f)
    steer("FreeWrist",12*a-14*b+c*(-10+3*cos(2*loop-.55))+7*f)
    val roll=listOf("Balance","Waist","Chest","OfferUpper","OfferElbow","OfferWrist").sumOf{p.getValue(it)}
    steer("Bloom",2.8-roll)
    p["Tuck"]=((-p.getValue("OfferUpper")-9)/35).coerceIn(0.0,1.0)
    steer("Reach",.2+ .72*c)
    steer("Fingers",-a+.82*b+.44*c)
    steer("Relax",-.6*b+.67*f)
    steer("Heat",.19+.62*a+.79*b+.6*c+.13*sin(loop*17))
    steer("Reflect",.31+.47*a+.59*b+.36*c+.14*breath)
    steer("Float",-.44*a+.9*b+c*(.4+.23*breath))
    steer("AshLeft",.37+.61*c+.39*b+.18*sin(loop*4))
    steer("AshRight",.37+.57*c+.39*b+.2*sin(loop*4-.4))
    val lift=pulse(t,2.22,3.08,9.75,10.78)
    p["RiseL"]=lift*(.73+.19*sin(2*loop-.55)+.07*cos(loop))
    p["RiseR"]=lift*(.84-.15*sin(2*loop-.5))
    p["Eclipse"]=pulse(t,2.03,2.63,10.01,10.71)
    p["Gold"]=pulse(t,2.27,2.84,9.82,10.6)*(.82+.13*sin(2*loop))
    fun gust(delay:Double):Double{
        val u=t-delay
        return .96*pulse(u,2.24,2.72,2.78,3.16)+(.64+.26*sin(2*(loop-delay)+.28)+.09*sin(5*(loop-delay)))*pulse(u,2.6,3.1,9.54,10.55)+.4*pulse(u,10.23,10.55,10.59,10.91)
    }
    for(side in listOf("Left","Right")){
        val sign=if(side=="Left")1.0 else -1.0
        val lag=if(sign==1.0)0.0 else .095
        for((id,deg,delay) in listOf(Triple("Mane",6.1,.085),Triple("Tips",8.4,.18),Triple("Curl",4.5,.065),
            Triple("Sash",6.4,.05),Triple("Tail",9.6,.23),Triple("Coat",4.8,.04),Triple("Hem",6.6,.17),Triple("Ivory",4.3,.105))){
            val q=gust(delay+lag)
            offset(id+side,sign*deg*q)
        }
    }
    offset("CuffLeft",-4.9*gust(.14))
    offset("CuffRight",5.2*gust(.22))
    offset("Flutter",.77*sin(5*loop)*lift)
    return p
}

private fun clips(pre:RigPreviewModel,idle:MotionClip):List<MotionClip>{
    val poses=(0..ticks).map{pose((it%ticks)/60.0,idle)}
    fun build(name:String,first:Int,last:Int):MotionClip{
        val curves=pre.rig.puppet.parameters.map{param->
            val id=param.id.raw
            val keys=(first..last).map{i->
                val value=poses[i][id.removePrefix("Param")]?:0.0
                MotionKey((i-first)/60f,value.toFloat().coerceIn(param.min,param.max),MotionInterpolation.LINEAR)
            }
            check(abs(keys.first().value-keys.last().value)<.0001){"Seam: $name $id"}
            MotionCurve(id,keys.filterIndexed{j,k->j==0||j==last-first||keys[j-1].value!=k.value||keys[j+1].value!=k.value})
        }
        return MotionClip(name,name,loop=true,duration=(last-first)/60f,fps=60f,fadeIn=0f,fadeOut=0f,curves=curves)
    }
    return listOf(build("Coronation",0,ticks),build("CrownedIdle",210,570))
}

private val points=listOf(0,54,90,115,126,137,147,154,161,168,175,184,190,210,236,265,298,355,402,459,512,540,570,588,600,612,627,645,662,682,713)
private suspend fun author(work:Path,source:Path,psd:Path,model:Path){
    val repository=ProjectRepository(writeHeadCache=false)
    repository.open(source).use{r->
        val doc=floatingRig(actionRig(r.history.head().snapshot))
        val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
        val idle=doc.rigEdits.motionClips.single{it.name=="AdventureIdle"}
        val edited=doc.copy(rigEdits=doc.rigEdits.copy(motionClips=listOf(idle)+clips(pre,idle)))
        val revision=WorkspaceRevisions.of(edited)
        val tree=WorkspaceHistoryTree(edited,revision,revision)
        val store=WorkspaceStore(work.resolve("history"))
        store.persistHistory("Sun",tree.state())
        val ir=RigIrCompiler.compile(pre)
        val engine=IrFrameRenderer.open(ir,false)
        val thumb=try{
            val raw=engine.render(emptyMap(),0f,io.github.psd2live.format.compile.FrameSpec.canvas(ir,480),null)
            ByteArrayOutputStream().also{ImageIO.write(image(raw.argb,raw.width,raw.height),"png",it)}.toByteArray()
        }finally{engine.close()}
        repository.save(ProjectSaveCapture("Sun",tree.state(),JsonObject(emptyMap()),psd,store,thumbnail=thumb),model)
    }
}

fun main(args:Array<String>)=runBlocking<Unit>{
    java.util.Locale.setDefault(java.util.Locale.ROOT)
    val work=Path.of(args[2])
    val studio=Studio(arrayOf("Draft",args[1],args[2],args[2],args[3]))
    val model=args.getOrNull(4)?.takeIf{it.isNotBlank()}?.let{Path.of(it)}?:work.resolve("Sun.psd2live")
    if(args.getOrNull(4).isNullOrBlank())author(work,studio.source,studio.psd,model)
    ZipFile(model.toFile()).use{f->
        check(f.getInputStream(f.getEntry("source/original.psd")).use{it.readBytes()}.contentEquals(Files.readAllBytes(studio.psd)))
    }
    ProjectRepository(writeHeadCache=false).open(model).use{r->
        val doc=r.history.head().snapshot
        val pre=WorkspacePreviewBuilder(deferRuntimeBundles=true).build(doc)
        val rig=pre.rig
        val ir=RigIrCompiler.compile(pre)
        val clip=doc.rigEdits.motionClips.single{it.name=="Coronation"}
        val idle=doc.rigEdits.motionClips.single{it.name=="CrownedIdle"}
        val ids=rig.puppet.drawables.associate{rig.layerIdByDrawableId.getValue(it.id.raw) to it.id.raw}
        println("Reopened ${doc.rigEdits.motionClips.map{it.name}} / ${ids.size} layers / ${rig.puppet.parameters.size} controls")
        val base=IrDeformationEvaluator.evaluate(ir,emptyMap()).worldPositions
        val renderer=IrFrameRenderer.open(ir,false)
        val positions=mutableListOf("tick,lotusX,lotusY,palmX,palmY,foreheadX,foreheadY,heartX,heartY,eyeRX,eyeRY,eyeLX,eyeLY,open,gold,eclipse")
        var low=1.0f
        var worst=""
        try{
            for(c in listOf(clip,idle)){
                val a=c.curves.associate{it.parameterId to it.keys.first().value}
                val b=c.curves.associate{it.parameterId to it.keys.last().value}
                val pix=renderer.render(a,0f,camera,null).argb.copyOf()
                check(pix.contentEquals(renderer.render(b,0f,camera,null).argb)){"Loop failed: ${c.name}"}
            }
            for(tick in 0 until ticks){
                val pose=MotionClips.sampleAll(clip,tick/60.0).mapKeys{it.key.raw}
                val pos=IrDeformationEvaluator.evaluate(ir,pose).worldPositions
                for(m in rig.puppet.drawables){
                    val id=m.id.raw;val idx=m.mesh!!.indices
                    val orig=base.getValue(id);val q=pos.getValue(id)
                    for(i in idx.indices step 3){
                        val a=2*idx[i];val b=2*idx[i+1];val c=2*idx[i+2]
                        fun area(v:FloatArray)=(v[b]-v[a])*(v[c+1]-v[a+1])-(v[b+1]-v[a+1])*(v[c]-v[a])
                        val ref=area(orig)
                        if(abs(ref)>1e-5){
                            val f=area(q)/ref
                            if(f<low){low=f;worst="tick $tick ${rig.layerIdByDrawableId.getValue(id)}"}
                        }
                    }
                }
                fun anchor(layer:String,x:Int,y:Int):String{
                    val id=ids.getValue(layer);val ref=base.getValue(id);val v=pos.getValue(id)
                    val j=(ref.indices step 2).minBy{hypot(ref[it]-x,ref[it+1]+y)}
                    return "%.3f,%.3f".format(v[j]+x-ref[j],-v[j+1]+y+ref[j+1])
                }
                positions+=listOf(tick,anchor("Lotus",752,317),anchor("OfferHand",742,380),anchor("Head",512,159),
                    anchor("Bodice",497,338),anchor("EyeIrisR",499,234),anchor("EyeIrisL",545,237),
                    pose["ParamEyeLOpen"],pose["ParamGold"],pose["ParamEclipse"]).joinToString(",")
                if(args[0]=="Pose" && tick !in points)continue
                val raw=renderer.render(pose,0f,camera,null).argb
                png(image(raw,1024,1024),work.resolve("Body/$tick.png"))
                if(tick%120==0)println("tick $tick")
            }
        }finally{renderer.close()}
        println("Minimum oriented area ratio $low ($worst)")
        check(low>0)
        Files.write(work.resolve("Anchors.csv"),positions)
    }
}
