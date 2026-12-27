import io.github.psd2live.document.*
import io.github.psd2live.rig.model.*
import kotlin.math.*

// Express the two pinned leg chains in world space, with no inherited translation.
// Hip and knee flex transfer the weight, the ankle and the entire foot stay fixed.
internal fun support(id:String,m:Drawable,src:DrawableMesh):Drawable{
    val fixed=m.copy(parentDeformerId=null,mesh=src,geometryGrid=null,blendShapes=emptyList())
    if(id.startsWith("Foot"))return fixed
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
    val weight=shape("Balance",joints[0].range){x,y,v->
        val a=v*PI/180;val u=x-502;val w=y-853
        val f=smooth(893.0,730.0,y)
        f*(u*(cos(a)-1)-w*sin(a)) to f*(u*sin(a)+w*(cos(a)-1))
    }
    val knee=shape(if(left)"KneeLeft" else "KneeRight",1f){_,y,v->
        val q=smooth(613.0,720.0,y)*smooth(890.0,723.0,y)
        q*v*3.8 to q*v*.92
    }
    return fixed.copy(blendShapes=listOf(weight,knee))
}

internal fun correctiveFields(id:String,drift:(String,(Double,Double)->Pair<Double,Double>)->Unit){
    // DBreath lifts the ribcage. Attenuate below the waist, independently of the hem swing.
    if(id in listOf("Chain","Watch","Bodice","Skirt","CoatLeft","CoatRight","IvoryLeft","IvoryRight","Lining","SashLeft","SashRight")){
        drift("Breath"){x,y->
            val q=if(id=="Bodice")smooth(325.0,445.0,y) else 1.0
            val sides=if(id=="Bodice")smooth(310.0,364.0,y)*smooth(417.0,370.0,y) else 0.0
            (x-497)*.023*sides to 4.5*q
        }
    }
    when(id){
        "Head"->{
            // The tip of the fringe occupies the triangular space between the
            // eyes. Roots, eye corners and nose highlight have zero weight.
            drift("Fringe"){x,y->
                val u=smooth(516.0,522.0,x)*smooth(543.0,533.0,x)
                val f=u*smooth(182.0,228.0,y)*smooth(243.0,234.0,y)
                val w=smooth(456.0,469.0,x)*smooth(483.0,475.0,x)*smooth(178.0,234.0,y)*smooth(255.0,238.0,y)
                (f*2.42+w*1.38) to (-f*.82+w*.34)
            }
            drift("Brow"){x,y->
                val right=smooth(488.0,504.0,x)*smooth(521.0,513.0,x)*smooth(198.0,208.0,y)*smooth(217.0,211.0,y)
                val left=smooth(537.0,545.0,x)*smooth(558.0,549.0,x)*smooth(205.0,215.0,y)*smooth(223.0,216.0,y)
                val u=right+left
                (right-left)*.57 to -2.05*u
            }
            drift("Lip"){x,y->
                val d=abs(x-524.2)
                val t=smooth(12.5,6.5,d)*smooth(253.0,260.0,y)*smooth(270.0,263.0,y)
                (x-524.2)*.15*t to t*(.52-2.28*smooth(.0,6.0,d))
            }
        }
        "OfferHand"->drift("Fingers"){x,y->
            val q=smooth(727.0,775.0,x)*smooth(405.0,373.0,y)
            val d=smooth(729.0,752.0,x)*smooth(376.0,359.0,y)
            val fingertip=smooth(748.0,770.0,x)*smooth(391.0,368.0,y)
            val pinky=smooth(765.0,791.0,x)*smooth(374.0,382.0,y)
            1.22*q-.42*d-.5*fingertip to -2.41*q+1.22*d-1.32*fingertip+1.7*pinky
        }
        "FreeHand"->drift("Relax"){x,y->
            val u=smooth(323.0,293.0,x)*smooth(522.0,558.0,y)
            val knuckle=smooth(313.0,294.0,x)*smooth(539.0,562.0,y)
            2.7*u+.93*knuckle to 1.54*u-1.25*knuckle
        }
        "HairLeft","HairRight"->drift("Wisp"){x,y->
            val a=smooth(277.0,418.0,y)*(if(id=="HairLeft")smooth(417.0,355.0,x) else .68+.32*smooth(425.0,474.0,y))
            val t=(x-500)*.061+y*.032
            a*(3.8+1.6*sin(t)) to a*(2.2*cos(t)+1.2)
        }
        "CoatLeft","IvoryLeft","CoatRight","IvoryRight"->drift("Flutter"){x,y->
            val s=if(id.endsWith("Left"))-1 else 1
            val f=smooth(579.0,834.0,y)*(if(id.startsWith("Ivory")) .67 else 1.0)
            val a=(x-500)*.034+s*y*.018
            f*(1.3+3.4*cos(a)) to s*f*(4.1+3.7*sin(a))
        }
        "Star"->{
            drift("Float"){_,_->1.5 to -12.5}
            drift("Rays"){x,y->
                val dx=x-748.0;val dy=y-302.0
                val strength=.22*smooth(7.0,42.0,hypot(dx,dy))
                dx*strength to dy*strength
            }
        }
        "OrbitGold","OrbitIce"->{
            val side=if(id=="OrbitGold")1.0 else -1.0
            drift("Float"){_,_->1.5 to -12.5}
            drift("OrbitX"){_,_->side*51.0 to side*(-13.0)}
            drift("OrbitY"){_,_->side*3.0 to side*15.0}
        }
    }
}
