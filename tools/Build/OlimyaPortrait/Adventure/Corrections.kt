import io.github.psd2live.rig.model.*
import kotlin.math.*

internal fun support(id:String,m:Drawable,src:DrawableMesh):Drawable{
    val fixed=m.copy(parentDeformerId=null,mesh=src,geometryGrid=null,blendShapes=emptyList())
    val p=src.positions
    val left=id.endsWith("Left")
    fun shape(param:String,amp:Float,field:(Double,Double,Double)->Pair<Double,Double>):BlendShapeBinding<MeshForm>{
        val keys=floatArrayOf(-amp,-amp*.5f,0f,amp*.5f,amp)
        return BlendShapeBinding(ParameterId("Param"+param),keys,2,keys.map{v->
            val data=FloatArray(p.size)
            for(i in p.indices step 2){
                val d=field(p[i].toDouble(),p[i+1].toDouble(),v.toDouble())
                data[i]=d.first.toFloat();data[i+1]=d.second.toFloat()
            }
            MeshForm(positionDeltas=data,drawOrder=m.drawOrder,opacity=m.opacity,multiplyColor=m.multiplyColor,screenColor=m.screenColor)
        })
    }
    // Keep the ankle and sole pinned. Only the crystal sways with the weight transfer.
    if(id.startsWith("Foot")){
        val shoe=shape(if(left)"BootLeft" else "BootRight",1f){x,y,v->
            val w=smooth(904.0,921.0,y)*smooth(939.0,925.0,y)*smooth(24.0,6.0,abs(x-if(left)452.0 else 597.0))
            2.9*w*v to -.61*w*abs(v)
        }
        return fixed.copy(blendShapes=listOf(shoe))
    }
    val weight=shape("Balance",joints[0].range){x,y,v->
        val a=v*PI/180;val u=x-515;val w=y-871
        val f=smooth(850.0,696.0,y)
        f*(u*(cos(a)-1)-w*sin(a)) to f*(u*sin(a)+w*(cos(a)-1))
    }
    val knee=shape(if(left)"KneeLeft" else "KneeRight",1f){_,y,v->
        val q=smooth(636.0,730.0,y)*smooth(850.0,731.0,y)
        q*v*3.12 to q*v*.8
    }
    return fixed.copy(blendShapes=listOf(weight,knee))
}

internal fun correctiveFields(id:String,drift:(String,(Double,Double)->Pair<Double,Double>)->Unit){
    if(id in listOf("Bodice","Skirt","CoatLeft","CoatRight","Lining")){
        drift("Breath"){x,y->
            val q=if(id=="Bodice")smooth(373.0,466.0,y) else 1.0
            val sides=if(id=="Bodice")smooth(326.0,374.0,y)*smooth(420.0,382.0,y) else 0.0
            (x-511)*.016*sides to 4.5*q
        }
    }
    when(id){
        "Head"->{
            drift("Fringe"){x,y->
                val t=smooth(519.0,533.0,x)*smooth(552.0,540.0,x)*smooth(204.0,245.0,y)*smooth(265.0,253.0,y)
                2.7*t to -.8*t
            }
            drift("Lip"){x,y->
                val d=abs(x-537.0);val t=smooth(14.0,7.0,d)*smooth(272.0,279.0,y)*smooth(291.0,283.0,y)
                (x-537)*.14*t to -t*(.2+2.9*smooth(1.0,8.0,d))
            }
            drift("Brow"){x,y->
                val a=smooth(493.0,510.0,x)*smooth(529.0,521.0,x)*smooth(222.0,232.0,y)*smooth(242.0,236.0,y)
                val b=smooth(546.0,554.0,x)*smooth(573.0,566.0,x)*smooth(230.0,237.0,y)*smooth(246.0,240.0,y)
                (a-b)*.4 to -1.9*a-1.0*b
            }
        }
        "HandFront","HandBack"->drift("Fingers"){x,y->
            val u=if(id=="HandFront")smooth(507.0,568.0,x) else -smooth(450.0,417.0,x)
            u*.84 to u*(1.63-.026*(y-426))
        }
        "HairLeft","HairRight"->drift("Wisp"){x,y->
            val f=smooth(303.0,470.0,y)*smooth(64.0,158.0,abs(x-510))
            3.5*f*sin((y-335)/41) to 1.9*f
        }
        "CoatLeft","CoatRight","Lining"->drift("Flutter"){x,y->
            val w=smooth(560.0,840.0,y)
            4.6*w*sin((y-595)/50) to w*(2.2*cos(x/42)-1.5)
        }
    }
}
