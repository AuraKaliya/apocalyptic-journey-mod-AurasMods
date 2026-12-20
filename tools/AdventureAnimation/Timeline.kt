import io.github.psd2live.algorithms.motion.*
import io.github.psd2live.core.*
import kotlinx.serialization.json.*
import kotlin.math.*

internal const val rate=60
internal fun JsonObject.string(k:String)=getValue(k).jsonPrimitive.content
internal class Shot(row:JsonObject){
    val state=row.string("state")
    val clip=row.string("clip")
    val loop=state=="Idle"
    val count=row.string("frames").toInt()
    val step=row.string("step").toInt()
    val length=count*step
    val pose=row.string("pose").toInt()-1
    val cue=row.string("cue")
    private val channels=row["channels"]?.jsonObject?.mapValues{it.value.jsonArray.map{v->v.jsonPrimitive.double}}?:emptyMap()
    init{
        require(state in setOf("Idle","Attack","Skill","Defend","Hit")&&clip.matches(Regex("[A-Za-z0-9_-]+")))
        require(count in 1..128&&step in 2..60&&pose in 0 until count)
        require(channels.values.all{it.size==count && it.all(Double::isFinite)})
    }
    // A one-shot starts on a readable silhouette and holds the final pose.
    // Interpolate monotonically between the prescribed game samples.
    private fun value(k:String,t:Int):Double{
        val values=channels[k]?:if(k=="Launch") return 0.0 else error("Missing $state / $k")
        val i=(t/step).coerceIn(0,count-1)
        if(i==count-1)return values.last()
        val a=values[i];val b=values[i+1]
        fun slope(j:Int):Double {
            val l=values[j]-values.getOrElse(j-1){values[j]}
            val r=values.getOrElse(j+1){values[j]}-values[j]
            return if(l*r<=0)0.0 else 2*l*r/(l+r)
        }
        val u=(t%step).toDouble()/step
        return a+(b-a)*u*u*(3-2*u)+u*(1-u)*((1-u)*slope(i)-u*slope(i+1))
    }

    fun build(rig:RigPreviewModel):MotionClip{
        val frames=mutableListOf<Map<String,Double>>()
        val x=mutableMapOf<String,Double>();val v=mutableMapOf<String,Double>()
        for(i in 0..length){
            val body=channels.keys.associateWith{value(it,i)}.toMutableMap()
            fun b(key:String)=body.getValue(key)
            val upper=b("Balance")+b("Waist")+b("Chest")
            val arm=upper+b("OfferUpper")+b("OfferElbow")+b("OfferWrist")
            val power=b("Power")
            val wave=2*PI*i/13
            val force=when(state){"Skill"->-power;"Hit"->-0.95;"Defend"->0.45;else->b("Balance")/3.6}
            // Secondary channels lag the driving joint, independent of render sampling.
            fun lag(key:String,goal:Double,hz:Double,max:Double){
                var pos=x[key]?:0.0
                var vel=v[key]?:0.0
                val w=2*PI*hz
                repeat(4){
                    vel+=((goal-pos)*w*w-1.36*w*vel)/240
                    pos+=vel/240
                }
                x[key]=pos;v[key]=vel
                body[key]=pos.coerceIn(-max,max)
            }
            body["KneeLeft"]=(-force).coerceIn(-1.0,1.0)
            body["KneeRight"]=force.coerceIn(-1.0,1.0)
            body["Breath"]=if(state=="Hit")-.94 else power*.92-.12
            body["EyeLOpen"]=b("Eyes");body["EyeROpen"]=b("Eyes")
            body["EyeBallX"]=b("LookX");body["EyeBallY"]=b("LookY")
            body["Brow"]=if(state=="Skill")0.55 else -0.94
            body["Lip"]=if(state=="Skill")0.37 else -0.8
            body["Bloom"]=-arm+2.4*sin(wave)
            body["Reach"]=if(state=="Hit")0.82 else 0.92
            body["Tuck"]=((-b("OfferUpper")-9)/35).coerceIn(0.0,1.0)
            body["CuffFold"]=((-b("OfferWrist")-5)/20).coerceIn(0.0,1.0)
            body["Bend"]=sin(wave);body["Curl"]=cos(wave)
            body["Heat"]=power;body["Reflect"]=power*(1-0.82*value("Launch",i))
            body["SparkLift"]=sin(wave-1);body["SparkFade"]=power*(.5+.5*cos(wave))
            body["AshLeft"]=power;body["AshRight"]=power*.84
            body["Fingers"]=(power*2-1)
            body["Relax"]=-force
            body["Sun"]=min(.96,0.55+abs(force)*.35)
            lag("Fringe",-force,5.0,1.0)
            lag("Wisp",force,4.1,1.0)
            lag("Halo",-upper*.36,5.7,6.0)
            lag("CuffRight",-arm*.46-force*3,5.2,6.8)
            lag("CuffLeft",-b("FreeUpper")*.4,5.0,6.8)
            for(side in listOf("Left","Right")){
                val scale=if(side=="Left")1.0 else .79
                val gust=if(state=="Skill")power*(if(side=="Left")1.0 else -1.0) else force*scale
                lag("Mane"+side,6.6*gust,4.3,7.0)
                lag("Tips"+side,8.3*gust,3.3,9.0)
                lag("Curl"+side,5.2*gust,5.2,6.8)
                lag("Sash"+side,6.9*gust,5.6,7.0)
                lag("Tail"+side,9.8*gust,4.2,10.0)
                lag("Coat"+side,4.85*gust,4.2,5.0)
                lag("Hem"+side,6.9*gust,3.5,7.0)
                lag("Ivory"+side,4.8*gust,4.1,5.0)
            }
            lag("Lining",3.5*force,4.2,4.0)
            lag("Skirt",2.9*force,5.3,3.0)
            lag("Flutter",force,4.4,1.0)
            frames+=body
        }
        val curves=rig.rig.puppet.parameters.map{p->
            val id=p.id.raw
            val keys=frames.mapIndexed {i,frame->
                val y=(frame[id.removePrefix("Param")]?:if(id=="ParamLaunch")0.0 else error("Unbound $id")).toFloat()
                check(y in p.min..p.max){"$state $id $y at $i outside ${p.min}..${p.max}"}
                MotionKey(i/rate.toFloat(),y,MotionInterpolation.LINEAR)
            }
            MotionCurve(id,keys.filterIndexed{i,k->i==0||i==length||keys[i-1].value!=k.value||keys[i+1].value!=k.value})
        }
        return MotionClip(clip,clip,loop=false,duration=length/rate.toFloat(),fps=rate.toFloat(),fadeIn=0f,fadeOut=0f,curves=curves)
    }
}
