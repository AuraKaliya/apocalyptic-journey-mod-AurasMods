import io.github.psd2live.rig.model.*
import io.github.psd2live.document.*
import kotlin.math.*

internal data class Joint(val id:String,val name:String,val parent:Int,val x:Int,val y:Int,val tx:Int,val ty:Int,val range:Float=7f)
internal val joints=listOf(
    Joint("Balance","悬浮重心",-1,487,401,500,308,2f),
    Joint("Chest","胸肩",0,483,365,505,262,2f),
    Joint("Head","颈部",1,508,252,532,155,5f),
    Joint("WingLeft","左羽翼",2,474,167,436,81),
    Joint("WingRight","右羽翼",2,562,165,592,100),
    Joint("Stream","面纱飘带",2,456,200,378,237,10f),
    Joint("LockLeft","左束发",2,471,237,415,330),
    Joint("LockRight","右束发",2,549,236,528,335),
    Joint("ManeLeft","左长发",2,480,218,372,315),
    Joint("TipsLeft","左发梢",8,372,315,288,493,10f),
    Joint("ManeRight","右长发",2,560,219,641,337),
    Joint("TipsRight","右发梢",10,641,337,731,506,10f),
    Joint("LowShoulder","舒展肩",1,440,300,402,397),
    Joint("LowElbow","舒展肘",12,402,397,310,438),
    Joint("LowHand","舒展腕",13,310,438,256,443,10f),
    Joint("HighShoulder","回收肩",1,551,300,587,394),
    Joint("HighElbow","回收肘",15,587,394,513,420),
    Joint("HighHand","回收腕",16,513,420,469,438,10f),
    Joint("SkirtLeft","左裙摆",0,463,390,360,560),
    Joint("SkirtRight","右裙摆",0,509,390,636,563),
    Joint("TailLeft","左纱尾",18,378,700,260,852,10f),
    Joint("TailRight","右纱尾",19,647,697,743,871,10f),
    Joint("NearHip","前腿",0,501,546,471,677,4f),
    Joint("NearKnee","前膝",22,471,677,586,809,4f),
    Joint("NearAnkle","前踝",23,586,809,600,899),
    Joint("NearTie","前足缎带",23,556,749,622,769,12f),
    Joint("FarHip","后腿",0,441,570,468,688,4f),
    Joint("FarKnee","后膝",26,468,688,510,869,4f),
    Joint("FarAnkle","后踝",27,510,869,520,975),
    Joint("FarTie","后足缎带",27,487,824,463,887,12f),
    Joint("Moon","月相",-1,512,412,306,210,3f),
    Joint("WaistBow","腰侧飘带",0,543,433,630,481)
)
internal fun smooth(a:Double,b:Double,x:Double):Double {val u=((x-a)/(b-a)).coerceIn(0.0,1.0);return u*u*(3-2*u)}
internal fun paint(id:String,x:Float,y:Float):Map<Int,Float>{
    fun one(i:Int)=mapOf(i to 1f)
    fun mix(a:Int,b:Int,f:Double)=mapOf(a to (1-f).toFloat(),b to f.toFloat()).filterValues{it>.00001f}
    fun ramp(a:Int,b:Int)=smooth(a.toDouble(),b.toDouble(),y.toDouble())
    return when(id){
        "Dress"->mix(0,1,ramp(390,321))
        "NeckBow","Gem"->one(1)
        "Knot"->one(0)
        "Shawl"->mix(1,15,ramp(303,353))
        "HairLeft","HairRight"->{
            val k=if(id=="HairLeft")8 else 10
            if(y<322)mix(2,k,ramp(221,315))else mix(k,k+1,ramp(322,460))
        }
        "LockLeft","LockRight"->mix(2,if(id=="LockLeft")6 else 7,ramp(238,316))
        "LowArm","HighArm"->{
            val low=id=="LowArm"
            val k=if(low)12 else 15
            if(y<371)mix(1,k,ramp(307,368))else {
                val w=if(low)smooth(423.0,362.0,x.toDouble())else smooth(600.0,544.0,x.toDouble())
                mix(k,k+1,w*ramp(371,402))
            }
        }
        "Skirt","Lining"->{
            val side=smooth(425.0,570.0,x.toDouble())
            val hem=ramp(438,633)*(.18+.82*smooth(32.0,163.0,abs(x-495.0)))
            mapOf(0 to (1-hem).toFloat(),18 to (hem*(1-side)).toFloat(),19 to (hem*side).toFloat()).filterValues{it>.00001f}
        }
        "TailLeft","TailRight"->{
            val k=if(id=="TailLeft")18 else 19
            mix(k,k+2,ramp(692,814))
        }
        "NearLeg","FarLeg"->{
            val near=id=="NearLeg";val k=if(near)22 else 26
            when{
                y<639->mix(0,k,ramp(566,635))
                y<747->mix(k,k+1,ramp(640,729))
                near->mix(k+1,k+2,ramp(770,855))
                else->mix(k+1,k+2,ramp(817,923))
            }
        }
        else->one(joints.indexOfFirst{it.id==id}.also{check(it>=0){id}})
    }
}
internal fun carrierBone(id:String,rows:List<Map<Int,Float>>)=when(id){
    "Skirt","Lining"->0
    "HairLeft"->8
    "HairRight"->10
    else->rows.flatMap{it.entries}.groupBy{it.key}.maxBy{e->e.value.sumOf{it.value.toDouble()}}.key
}
internal val controls=listOf(
    ctrl("ParamBreath","随潮升降"),ctrl("ParamSigh","呼吸"),ctrl("ParamLash","闭目舒展"),
    ctrl("ParamLip","唇角"),ctrl("ParamFringe","刘海"),ctrl("ParamFingers","指尖微曲"),
    ctrl("ParamFlutter","波纹裙裾"),ctrl("ParamWisp","发丝回流")
)+Light.names.map{ctrl("Param"+it.key,it.value,0f,1f,0f)}
internal fun nativeTree(params:List<Parameter>):List<ParameterNode>{
    fun family(id:String):Int{
        val key=id.removePrefix("Param")
        val i=joints.indexOfFirst{it.id==key}
        return when{
            i in 2..5||key in listOf("Fringe","Lash","Lip")->1
            i in 6..11||key=="Wisp"->2
            i in 12..17||key=="Fingers"->3
            i in 18..21||key=="Flutter"||i==31->4
            i in 22..29->5
            key in Light.names||i==30->6
            else->0
        }
    }
    return listOf("悬浮与呼吸","闭目与羽翼","长发与发梢","肩肘与手指","裙摆与纱尾","双足与系带","月色与折光").mapIndexed{i,s->
        ParameterNode.Group(ParameterGroupId("Adventure"+i),s,i==0,group(params.filter{family(it.id.raw)==i}))
    }
}
