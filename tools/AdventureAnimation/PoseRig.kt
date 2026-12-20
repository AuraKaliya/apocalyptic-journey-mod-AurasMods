import io.github.psd2live.core.RigCheckpoint
import io.github.psd2live.project.WorkspaceDocument
import io.github.psd2live.rig.model.*
import kotlin.math.*

// Keep every P02 key intact. Extend only the joints that need a larger working arc.
// In this rig each endpoint is a weighted rotation around a fixed joint. Recover its
// radial and tangential components from the two symmetric samples, not a linear pull.
private val limits=mapOf("Balance" to 4, "Waist" to 9, "Chest" to 7, "Head" to 14,
    "FreeUpper" to 33, "FreeElbow" to 25, "FreeWrist" to 22, "OfferUpper" to 62,
    "OfferElbow" to 45, "OfferWrist" to 38, "Bloom" to 65).mapKeys{"Param"+it.key}.mapValues{it.value.toFloat()}

private fun extend(k:FloatArray,limit:Float):FloatArray{
    require(k.first()==-k.last() && k.any{it==0f} && limit>=k.last())
    val extra=(0 until ceil((limit-k.last())/5).toInt()).map{limit-it*5}
    return ((extra.map{-it})+k.toList()+extra.reversed()).toFloatArray()
}
private class Arc(a:Float,b:Float){
    val radial=(sin(b*PI/360)/sin(a*PI/360)).pow(2)
    val tangent=sin(b*PI/180)/sin(a*PI/180)
    fun at(lo:Float,mid:Float,hi:Float)=(mid+.5*(radial*(lo+hi-2.0*mid)+tangent*(hi-lo))).toFloat()
}
private fun extend(d:Deformer.Rotation):Deformer.Rotation {
    var grid=d.geometryGrid
    val axis=grid?.axes?.singleOrNull()
    if(axis!=null && axis.parameterId.raw in limits){
        val original=checkNotNull(grid).cells.associate{axis.keys[it.coordinate.single()] to it.form}
        val keys=extend(axis.keys,limits.getValue(axis.parameterId.raw))
        val lo=original.getValue(axis.keys.first());val mid=original.getValue(0f);val hi=original.getValue(axis.keys.last())
        grid=KeyformGrid(listOf(KeyformAxis(axis.parameterId,keys)),keys.mapIndexed{i,x->
            val arc=Arc(axis.keys.last(),x)
            val form=original[x]?:RotationPivotForm(arc.at(lo.originX,mid.originX,hi.originX),
                arc.at(lo.originY,mid.originY,hi.originY),x,mid.scale)
            KeyformCell(intArrayOf(i),form)
        })
    }
    val shapes=d.blendShapes.map { binding->
        val limit=limits[binding.parameterId.raw]?:return@map binding
        val keys=extend(binding.keys,limit)
        val b=checkNotNull(binding.forms.last())
        val forms=keys.map { x->
            val i=binding.keys.indexOfFirst{it==x}
            if(i>=0)binding.forms[i] else RotationForm(b.originX,b.originY,x,b.scale,b.flipX,b.flipY,b.opacity,b.multiplyColor,b.screenColor)
        }
        BlendShapeBinding(binding.parameterId,keys,keys.indexOfFirst{it==0f},forms,binding.limits)
    }
    return d.copy(geometryGrid=grid,blendShapes=shapes)
}
// On a bent elbow the inside of the sleeve needs a longer fold than a vertical
// strip of skin weights allows. Fan the cloth around the joint and preserve
// radial length. Keep the gold cuff and the hand rigid beyond the wrist.
private fun swing(m:Drawable,elbow:Boolean,degrees:Float):FloatArray {
    val p=m.mesh!!.positions
    val height=if(elbow)hypot(50.0,96.0) else 0.0
    val theta=atan2(96.0,50.0)+PI*.5
    fun ease(t:Double)=t.coerceIn(0.0,1.0).let{it*it*(3-2*it)}
    val result=FloatArray(p.size)
    for(i in p.indices step 2) {
        val x=p[i].toDouble()
        val y=p[i+1]+height
        val weight=if(!elbow)1.0 else {
            val a=atan2(y,x)+theta
            val u=if(a>4.12)a-PI*2 else a
            val angular=ease((u+2.1)/1.37)*ease((4.12-u)/2.8)
            .5+(angular-.5)*ease(hypot(x,y)/18)
        }
        val t=degrees*PI/180*weight
        result[i]=((cos(t)-1)*x-sin(t)*y).toFloat()
        result[i+1]=(sin(t)*x+(cos(t)-1)*y).toFloat()
    }
    return result
}

private fun extend(binding:BlendShapeBinding<MeshForm>,layer:String,mesh:Drawable):BlendShapeBinding<MeshForm> {
    val param=binding.parameterId.raw
    val limit=limits[param]?:return binding
    val keys=extend(binding.keys,limit)
    val lo=checkNotNull(binding.forms.first());val hi=checkNotNull(binding.forms.last())
    val forms=keys.map { x->
        val i=binding.keys.indexOfFirst{it==x}
        when{
            i>=0->binding.forms[i]
            // This lock lies behind the moving sleeve and should come free of it.
            layer=="HairRight" && param=="ParamOfferUpper" -> if(x>0)hi else lo
            else->{
                val arc=Arc(binding.keys.last(),x)
                val deltas=if(param in setOf("ParamOfferElbow","ParamOfferWrist","ParamFreeWrist"))
                    swing(mesh,param=="ParamOfferElbow",x)
                else FloatArray(hi.positionDeltas.size){j->arc.at(lo.positionDeltas[j],0f,hi.positionDeltas[j])}
                MeshForm(deltas,hi.drawOrder,hi.opacity,hi.multiplyColor,hi.screenColor)
            }
        }
    }
    return BlendShapeBinding(binding.parameterId,keys,keys.indexOfFirst{it==0f},forms,binding.limits)
}

private val tuck=Parameter(ParameterId("ParamTuck"),"托莲侧后发接肩",0f,1f,0f)
private val cuff=Parameter(ParameterId("ParamCuffFold"),"立掌收袖",0f,1f,0f)
private fun join(m:Drawable,hair:Boolean):BlendShapeBinding<MeshForm> {
    // Correct the hidden hair root and the wrist lining in the parent joint's
    // space. The neutral shape is identically zero on the original idle.
    val angle=if(hair)atan2(2.0,102.0) else atan2(96.0,50.0)+PI*.5
    val co=cos(angle);val si=sin(angle)
    val xy=m.mesh!!.positions
    val delta=FloatArray(xy.size)
    for(i in xy.indices step 2){
        val x=co*xy[i]-si*xy[i+1]+if(hair)507 else 569
        val y=si*xy[i]+co*xy[i+1]+if(hair)281 else 325
        fun ramp(a:Double,b:Double,z:Double)=((z-a)/(b-a)).coerceIn(0.0,1.0)
        val f=if(hair)ramp(256.0,373.0,y)*ramp(469.0,380.0,y)*ramp(666.0,585.0,x)
            else ramp(683.0,716.0,x)*ramp(437.0,395.0,y)
        val dx=if(hair)-4*f else -19*f
        val dy=if(hair)-49*f else 2*f
        delta[i]=(co*dx+si*dy).toFloat()
        delta[i+1]=(-si*dx+co*dy).toFloat()
    }
    val forms=listOf(FloatArray(delta.size),delta).map{MeshForm(it,m.drawOrder,m.opacity,m.multiplyColor,m.screenColor)}
    return BlendShapeBinding(if(hair)tuck.id else cuff.id,floatArrayOf(0f,1f),0,forms)
}

private val launch=Parameter(ParameterId("ParamLaunch"),"火莲离手",0f,1f,0f)
private fun release(m:Drawable):BlendShapeBinding<MeshForm> {
    val t=atan2(1.0,81.0) // Bloom bone in the P02 painting
    val keys=floatArrayOf(0f,1f)
    val forms=keys.map{x->
        val deltas=FloatArray(m.mesh!!.positions.size){i->
            (x*if(i%2==0) (98*cos(t)-6*sin(t)) else (-98*sin(t)-6*cos(t))).toFloat()
        }
        MeshForm(deltas,m.drawOrder,m.opacity,m.multiplyColor,m.screenColor)
    }
    return BlendShapeBinding(launch.id,keys,0,forms)
}
internal fun actionRig(doc:WorkspaceDocument):WorkspaceDocument {
    val edits=doc.rigEdits
    val source=checkNotNull(RigCheckpoint.decode(edits.authoringJournal.single()))
    val rig=source.authored.rig
    val p=rig.puppet
    val expanded=p.copy(
        parameters=p.parameters.map {a->limits[a.id.raw]?.let{a.copy(min=-it,max=it)}?:a}+listOf(launch,tuck,cuff),
        parameterTree=p.parameterTree+listOf(launch,tuck,cuff).map{ParameterNode.Param(it.id)},
        deformers=p.deformers.map{if(it is Deformer.Rotation)extend(it) else it},
        drawables=p.drawables.map { m->
            val layer=rig.layerIdByDrawableId.getValue(m.id.raw)
            val shapes=m.blendShapes.map{extend(it,layer,m)}
            m.copy(blendShapes=when(layer){
                "Lotus","LightAura","Spark" -> shapes+release(m)
                "HairRight" -> shapes+join(m,true)
                "OfferSleeve","CuffLight" -> shapes+join(m,false)
                else -> shapes
            })
        }
    )
    val sk=checkNotNull(edits.skeleton)
    val bones=sk.bones.map{b->limits[b.parameterId]?.let{b.copy(minAngle=-it,maxAngle=it)}?:b}
    val journal=RigCheckpoint.encode(source.authored.copy(rig=rig.copy(puppet=expanded)),source.bindingKey)
    return doc.copy(rigEdits=edits.copy(skeleton=sk.copy(bones=bones),authoringJournal=listOf(journal)))
}
