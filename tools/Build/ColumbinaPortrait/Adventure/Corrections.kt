import io.github.psd2live.rig.model.*
import kotlin.math.*

// Both feet are airborne. No locked supporting boot and no eye-opening surface.
internal fun bodyMotion()=motionAxis("Breath",0f,0f,0f,-10.5f)
internal fun bindPart(id:String,raw:Drawable,source:DrawableMesh,find:(String)->Drawable,skin:()->Drawable):Drawable=
    Light.bind(id,skin())

internal fun correctiveFields(id:String,drift:(String,(Double,Double)->Pair<Double,Double>)->Unit){
    fun spot(x:Double,y:Double,rx:Double,ry:Double)=exp(-(x/rx).pow(2)-(y/ry).pow(2))
    when(id){
        "Head"->{
            drift("Lash"){x,y->
                val a=spot(x-512,y-205,12.0,5.0)+spot(x-550,y-217,10.0,5.0)
                .13*a to -.94*a
            }
            drift("Lip"){x,y->val a=spot(x-524,y-236,10.0,4.0);(x-524)*.09*a to -.87*a}
            drift("Fringe"){x,y->val a=spot(x-536,y-183,36.0,16.0);2.53*a to -1.1*a}
        }
        "Dress","Gem","NeckBow","Shawl","Knot"->drift("Sigh"){x,y->
            val a=spot(x-488,y-326,85.0,39.0)
            (x-488)*.024*a to -2.22*a
        }
        "HighHand","LowHand"->drift("Fingers"){x,y->
            val high=id=="HighHand"
            val a=if(high)smooth(508.0,477.0,x)*smooth(411.0,440.0,y) else smooth(313.0,270.0,x)*smooth(424.0,451.0,y)
            1.6*a to (if(high)-1.8 else 2.27)*a
        }
        "HairLeft","HairRight"->drift("Wisp"){x,y->
            val a=smooth(300.0,508.0,y)*cos(x*.034+y*.017)
            4.37*a to -3.1*a
        }
        "Skirt","Lining","TailLeft","TailRight"->drift("Flutter"){x,y->
            val a=smooth(406.0,670.0,y)*smooth(35.0,160.0,abs(x-501))*sin(x*.038-y*.012)
            -2.33*a to 4.72*a
        }
    }
}
