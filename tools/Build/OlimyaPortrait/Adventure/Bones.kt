import io.github.psd2live.rig.model.*
import io.github.psd2live.document.*
import kotlin.math.*

internal data class Joint(val id:String,val name:String,val parent:Int,val x:Int,val y:Int,val tx:Int,val ty:Int,val range:Float=7f)
internal val joints=listOf(
    Joint("Balance","重心",-1,515,871,505,467,1.6f),
    Joint("Waist","腰",0,505,467,511,389,2f),
    Joint("Chest","胸肩",1,511,389,526,313,2f),
    Joint("Head","头颈",2,526,300,534,206,5f),
    Joint("Hat","帽檐",3,523,211,485,136,4f),
    Joint("Tip","帽尖",4,476,133,404,180,9f),
    Joint("Charm","星坠",5,402,176,402,210,16f),
    Joint("Earring","耳坠",3,492,276,492,300,12f),
    Joint("Jewel","胸针",2,514,330,500,359,7f),
    Joint("ManeLeft","左长发",3,477,243,403,349),
    Joint("TipsLeft","左卷梢",9,403,349,338,483,10f),
    Joint("ManeRight","右长发",3,578,253,611,357),
    Joint("TipsRight","右卷梢",11,611,357,628,478,10f),
    Joint("LockLeft","左鬓发",3,483,264,421,400),
    Joint("LockRight","右鬓发",3,582,266,545,399),
    Joint("UpperLeft","近侧上臂",2,452,344,414,466,3f),
    Joint("FoldFront","近侧前臂",15,414,466,485,446,3f),
    Joint("HandFront","近侧腕",16,485,446,563,430,3f),
    Joint("UpperRight","远侧上臂",2,578,343,578,464,3f),
    Joint("FoldBack","远侧前臂",18,578,464,474,444,3f),
    Joint("HandBack","远侧腕",19,474,444,427,422,3f),
    Joint("CuffFront","近侧袖口",16,479,446,464,518),
    Joint("CuffBack","远侧袖口",19,500,458,508,532),
    Joint("CoatLeft","左外摆",0,438,499,368,695,5f),
    Joint("HemLeft","左金绣",23,368,695,355,878,8f),
    Joint("CoatRight","右外摆",0,563,498,653,691,5f),
    Joint("HemRight","右金绣",25,653,691,661,876,8f),
    Joint("Skirt","短裙",0,506,471,503,623,3f),
    Joint("Lining","星空内衬",0,498,549,519,795,4f)
)
internal fun smooth(a:Double,b:Double,x:Double):Double {val u=((x-a)/(b-a)).coerceIn(0.0,1.0);return u*u*(3-2*u)}
internal fun paint(id:String,x:Float,y:Float):Map<Int,Float>{
    fun one(i:Int)=mapOf(i to 1f)
    fun mix(a:Int,b:Int,f:Double)=mapOf(a to (1-f).toFloat(),b to f.toFloat()).filterValues{it>.00001f}
    fun ramp(a:Int,b:Int)=smooth(a.toDouble(),b.toDouble(),y.toDouble())
    return when(id){
        "Bodice"->if(y>393)mix(0,1,ramp(454,396)) else mix(1,2,ramp(396,334))
        "HairLeft","HairRight"->{
            val k=if(id=="HairLeft")9 else 11
            if(y<325)mix(3,k,ramp(247,323))else mix(k,k+1,ramp(325,431))
        }
        "LockLeft","LockRight"->mix(3,if(id=="LockLeft")13 else 14,ramp(275,377))
        "Tip"->mix(4,5,smooth(493.0,431.0,x.toDouble()))
        "Hat"->mix(3,4,ramp(252,184))
        "UpperLeft","UpperRight"->mix(2,if(id=="UpperLeft")15 else 18,ramp(350,412))
        "CuffFront","CuffBack"->{
            val side=id=="CuffFront";val k=if(side)16 else 19
            val elbow=if(side)smooth(424.0,480.0,x.toDouble()) else smooth(568.0,512.0,x.toDouble())
            val tip=ramp(463,522)
            mapOf(k-1 to ((1-elbow)*(1-tip)).toFloat(),k to (elbow*(1-tip)).toFloat(),(if(side)21 else 22) to tip.toFloat()).filterValues{it>.0001f}
        }
        "CoatLeft","CoatRight"->{
            val k=if(id=="CoatLeft")23 else 25
            if(y<635)mix(0,k,ramp(514,631)) else mix(k,k+1,ramp(635,799))
        }
        "Skirt","Lining"->mix(0,if(id=="Skirt")27 else 28,ramp(500,624))
        else->when{
            id.startsWith("Eye")->one(3)
            id.startsWith("Leg")||id.startsWith("Foot")->one(0)
            else->one(joints.indexOfFirst{it.id==id}.also{check(it>=0){id}})
        }
    }
}
internal fun carrierBone(id:String,rows:List<Map<Int,Float>>)=when(id){
    "CuffFront"->16
    "CuffBack"->19
    "Bodice"->1
    "HairLeft"->9
    "HairRight"->11
    else->rows.flatMap{it.entries}.groupBy{it.key}.maxBy{e->e.value.sumOf{it.value.toDouble()}}.key
}
internal val controls=listOf(
    ctrl("ParamBreath","呼吸"),ctrl("ParamKneeLeft","左膝承重"),ctrl("ParamKneeRight","右膝承重"),
    ctrl("ParamFringe","刘海"),ctrl("ParamBrow","挑眉"),ctrl("ParamLip","唇角"),
    ctrl("ParamEyeLOpen","左眼开合",0f,1f,1f),ctrl("ParamEyeROpen","右眼开合",0f,1f,1f),
    ctrl("ParamEyeBallX","视线水平"),ctrl("ParamEyeBallY","视线升降"),
    ctrl("ParamFingers","指尖回扣"),ctrl("ParamFlutter","衣摆波纹"),ctrl("ParamWisp","卷发轻拂"),
    ctrl("ParamBootLeft","左靴挂件"),ctrl("ParamBootRight","右靴挂件")
)+Light.names.map{ctrl("Param"+it.key,it.value,0f,1f,0f)}
internal fun nativeTree(params:List<Parameter>):List<ParameterNode>{
    fun family(id:String):Int{
        val key=id.removePrefix("Param")
        val i=joints.indexOfFirst{it.id==key}
        return when{
            key.startsWith("Eye") || key in listOf("Fringe","Brow","Lip") || i==3->1
            i in 4..8->2
            i in 9..14||key=="Wisp"->3
            i in 15..22||key=="Fingers"->4
            i>=23||key=="Flutter"->5
            key in Light.names->6
            else->0
        }
    }
    return listOf("站姿与呼吸","头部与目光","帽饰与水晶","卷发与鬓发","抱臂与双袖","裙摆与星空","折光").mapIndexed{i,s->
        ParameterNode.Group(ParameterGroupId("Adventure"+i),s,i==0,group(params.filter{family(it.id.raw)==i}))
    }
}
