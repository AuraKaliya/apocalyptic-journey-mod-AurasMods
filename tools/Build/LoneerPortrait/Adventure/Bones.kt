import io.github.psd2live.rig.model.*
import io.github.psd2live.document.*
import kotlin.math.*

// Left and Right refer to the screen. Anatomical eye L is on screen right.
internal data class Joint(val id:String,val name:String,val parent:Int,val x:Int,val y:Int,val tx:Int,val ty:Int,val range:Float=7f)
internal val joints=listOf(
    Joint("Balance","重心",-1,502,853,495,455,1.5f),
    Joint("Waist","腰",0,495,455,496,395,3f),
    Joint("Chest","胸肩",1,496,395,503,303,3f),
    Joint("Head","头颈",2,507,281,517,179,6f),
    Joint("FreeUpper","垂手侧上臂",2,445,324,406,431),
    Joint("FreeElbow","垂手侧前臂",4,406,431,348,514),
    Joint("FreeWrist","垂手腕",5,348,514,302,546,10f),
    Joint("OfferUpper","托星侧上臂",2,569,325,619,421,14f),
    Joint("OfferElbow","托星侧前臂",7,619,421,691,399,11f),
    Joint("OfferWrist","托星腕",8,691,399,750,384,10f),
    Joint("Bloom","星芒朝向",9,747,372,748,302,13f),
    Joint("Veil","头纱",3,507,164,384,297,6f),
    Joint("ManeLeft","左长发",3,461,225,404,315),
    Joint("TipsLeft","左侧卷发梢",12,404,315,334,415,9f),
    Joint("ManeRight","右长发",3,564,245,587,325),
    Joint("TipsRight","右侧发梢",14,587,325,609,422,9f),
    Joint("CurlLeft","左发辫",3,472,258,453,342),
    Joint("CurlRight","右发辫",3,560,261,552,353),
    Joint("CuffLeft","垂手袖角",5,383,468,389,549),
    Joint("CuffRight","托星袖角",8,660,403,693,494),
    Joint("SashLeft","左腰带",0,479,411,433,477),
    Joint("SashRight","右腰带",0,492,413,503,470),
    Joint("TailLeft","左带尾",20,433,477,354,565,10f),
    Joint("TailRight","右带尾",21,503,470,525,583,10f),
    Joint("CoatLeft","左外袍",0,452,481,349,682,5f),
    Joint("CoatRight","右外袍",0,547,477,644,678,5f),
    Joint("HemLeft","左星绣",24,349,682,306,860),
    Joint("HemRight","右星绣",25,644,678,689,863),
    Joint("IvoryLeft","左内摆",0,453,486,379,800,5f),
    Joint("IvoryRight","右内摆",0,544,483,635,804,5f),
    Joint("Lining","后裙衬",0,502,505,510,789,4f),
    Joint("Skirt","短裙",0,491,469,488,613,3f),
    Joint("Chain","怀表链",0,518,435,563,487,7f),
    Joint("Watch","怀表与星坠",32,563,486,595,566,9f)
)
internal fun ramp(a:Float,b:Float,x:Float):Float {val u=((x-a)/(b-a)).coerceIn(0f,1f);return u*u*(3-2*u)}
internal fun smooth(a:Double,b:Double,x:Double):Double {val u=((x-a)/(b-a)).coerceIn(0.0,1.0);return u*u*(3-2*u)}
private fun blend(a:Int,b:Int,f:Float)=when{
    f<=.001f->mapOf(a to 1f)
    f>=.999f->mapOf(b to 1f)
    else->mapOf(a to 1f-f,b to f)
}
internal fun paint(id:String,x:Float,y:Float):Map<Int,Float>{
    fun one(i:Int)=mapOf(i to 1f)
    fun chain(a:Int,b:Int,c:Int,t:Float,v:Float)=
        mapOf(a to 1-t,b to t*(1-v),c to t*v).filterValues{it>0f}
    return when(id){
        "Bodice"->chain(0,1,2,ramp(445f,385f,y),ramp(388f,322f,y))
        "Head"->one(3)
        "FreeSleeve"->chain(4,5,18,ramp(401f,453f,y),ramp(478f,544f,y)*ramp(352f,389f,x))
        "FreeHand"->blend(5,6,ramp(351f,329f,x))
        "OfferSleeve"->{
            val arm=chain(7,8,19,ramp(594f,642f,x),ramp(419f,490f,y))
            val pinned=ramp(386f,315f,y)*ramp(600f,557f,x)
            arm.mapValues{it.value*(1-pinned)}+(2 to pinned)
        }
        "OfferHand"->blend(8,9,ramp(688f,710f,x))
        "Star"->one(10)
        "Veil"->{
            // The lace can lift, but the fold tucked into the left curl
            // travels with it instead of cutting a slit through the veil.
            val seam=ramp(246f,310f,y)*ramp(435f,397f,x)
            val veil=blend(3,11,ramp(190f,305f,y))
            veil.mapValues{it.value*(1-seam)}+(12 to seam)
        }
        "Chain"->blend(0,32,ramp(450f,486f,y))
        "Watch"->one(33)
        "HairLeft"->{
            val loose=ramp(431f,364f,x)
            val tie=ramp(318f,405f,y)*ramp(357f,410f,x)
            val hair=chain(3,12,13,ramp(228f,307f,y),ramp(319f,400f,y)*loose)
            hair.mapValues{it.value*(1-tie)}+(2 to tie)
        }
        "HairRight"->{
            // The lower lock hangs behind the arm. Do not stretch it by the
            // sleeve's angle. The short foreground curl stays above the arm.
            val tie=ramp(347f,403f,y)*ramp(617f,578f,x)
            val hair=chain(3,14,15,ramp(250f,328f,y),ramp(332f,422f,y))
            val tail=blend(2,15,.66f*ramp(394f,483f,y))
            val f=tie
            val shoulder=ramp(311f,374f,y)*ramp(584f,627f,x)*ramp(404f,379f,y)*.43f
            (hair.keys+tail.keys+7).associateWith{j->
                ((hair[j]?:0f)*(1f-f)+(tail[j]?:0f)*f)*(1f-shoulder)+(if(j==7)shoulder else 0f)
            }.filterValues{it>.00001f}
        }
        "LockLeft"->blend(3,16,ramp(249f,315f,y))
        "LockRight"->blend(3,17,ramp(263f,325f,y))
        "SashLeft"->chain(0,20,22,ramp(420f,475f,y),ramp(478f,545f,y))
        "SashRight"->chain(0,21,23,ramp(416f,471f,y),ramp(480f,542f,y))
        "CoatLeft"->chain(0,24,26,ramp(509f,676f,y),ramp(669f,791f,y))
        "CoatRight"->chain(0,25,27,ramp(510f,670f,y),ramp(660f,790f,y))
        "IvoryLeft"->blend(0,28,ramp(532f,684f,y))
        "IvoryRight"->blend(0,29,ramp(532f,684f,y))
        "Lining"->blend(0,30,ramp(614f,767f,y))
        "Skirt"->blend(0,31,ramp(479f,594f,y))
        "LegLeft","LegRight","FootLeft","FootRight"->one(0)
        else->if(id.startsWith("Eye"))one(3) else error("Unbound $id")
    }
}
internal fun carrierBone(id:String,rows:List<Map<Int,Float>>)=when(id){
    "FreeSleeve"->5
    "OfferSleeve"->8
    "HairLeft"->12
    "HairRight"->14
    "Bodice"->1
    "CoatLeft"->24
    "CoatRight"->25
    "SashLeft"->20
    "SashRight"->21
    else->rows.flatMap{it.entries}.groupBy{it.key}.maxBy{e->e.value.sumOf{it.value.toDouble()}}.key
}
internal val controls=listOf(
    ctrl("ParamFringe","额发轻摆"),ctrl("ParamBrow","眉峰舒展"),ctrl("ParamLip","唇角放松"),
    ctrl("ParamBreath","呼吸"),ctrl("ParamKneeLeft","左膝承重"),ctrl("ParamKneeRight","右膝承重"),
    ctrl("ParamEyeLOpen","左眼开合",0f,1f,1f),ctrl("ParamEyeROpen","右眼开合",0f,1f,1f),
    ctrl("ParamEyeBallX","视线 水平"),ctrl("ParamEyeBallY","视线 垂直"),
    ctrl("ParamFloat","晨星离掌"),ctrl("ParamRays","星芒舒展"),
    ctrl("ParamOrbitX","星屑环绕 横向"),ctrl("ParamOrbitY","星屑环绕 纵向"),
    ctrl("ParamOrbitGold","金色星屑",0f,1f,0f),ctrl("ParamOrbitIce","冰蓝星屑",0f,1f,0f),
    ctrl("ParamRadiance","晨星亮度",0f,1f,0f),ctrl("ParamReflect","掌心与侧脸受光",0f,1f,0f),
    ctrl("ParamStitchLeft","左裙星绣",0f,1f,0f),ctrl("ParamStitchRight","右裙星绣",0f,1f,0f),
    ctrl("ParamGlass","表镜闪光",0f,1f,0f),
    ctrl("ParamFingers","托星指尖"),ctrl("ParamRelax","垂手指尖"),ctrl("ParamFlutter","裙边起伏"),
    ctrl("ParamWisp","发丝轻拂")
)
internal fun nativeTree(params:List<Parameter>):List<ParameterNode>{
    fun family(id:String):Int{
        val key=id.removePrefix("Param")
        val i=joints.indexOfFirst{it.id==key}
        return when{
            key.startsWith("Eye") || key in listOf("Fringe","Brow","Lip") || i==3->1
            i in 4..9||i in 18..19||key in listOf("Fingers","Relax")->2
            i==10||key.startsWith("Orbit")||key in listOf("Float","Rays","Radiance","Reflect","Glass","StitchLeft","StitchRight")->3
            i in 11..17||key in listOf("Wisp")->4
            i>=20||key=="Flutter"->5
            else->0
        }
    }
    return listOf("站姿与呼吸","头部与目光","手臂与袖口","晨星与受光","头纱与发辫","怀表、衣带与裙摆").mapIndexed{i,s->
        ParameterNode.Group(ParameterGroupId("Adventure"+i),s,i==0,group(params.filter{family(it.id.raw)==i}))
    }
}
