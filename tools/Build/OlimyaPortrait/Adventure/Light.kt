import io.github.psd2live.rig.model.*
import kotlin.math.*

internal object Light{
    private val accents=mapOf("Petal" to "Hat","GoldStar" to "Charm","Violet" to "Jewel",
        "SilkL" to "CoatLeft","SilkR" to "CoatRight","Galaxy" to "Lining")
    val names=mapOf("Petal" to "金花反光","GoldStar" to "星芒","Violet" to "水晶折光",
        "SilkL" to "左摆金线","SilkR" to "右摆金线","Galaxy" to "星河")
    fun carrier(name:String)=accents[name]?:name
    fun layers(source:List<Plate>)=source.flatMap{p->
        val id=accents.entries.firstOrNull{it.value==p.id}?.key
        if(id==null)listOf(p) else{
            val light=raster(id,p.x,p.y,p.w,p.h){x,y->
                val i=((y-p.y)*p.w+x-p.x)*4
                val a=p.rgba[i+3].toInt() and 255
                val r=p.rgba[i].toInt() and 255
                val b=p.rgba[i+2].toInt() and 255
                val f=when(id){
                    "Petal"->exp(-((x-473.0).pow(2)+(y-190.0).pow(2))/450)
                    "GoldStar","Violet"->.78
                    "Galaxy"->smooth(94.0,186.0,r.toDouble())*(.5+.49*cos(x*.143-y*.13))
                    else->smooth(25.0,100.0,(r-b).toDouble())*(.51+.46*cos(y*.059+x*.032))
                }
                ((a*f).roundToInt() shl 24) or (if(id=="Violet")0xfbc4ff else if(id=="Galaxy")0xa9eaff else 0xffeb96)
            }
            listOf(p,light)
        }
    }
    fun bind(id:String,m:Drawable):Drawable{
        if(id !in accents)return m
        val keys=floatArrayOf(0f,.5f,1f)
        val grid=KeyformGrid(listOf(axis("Param"+id,*keys)),keys.mapIndexed{i,t->
            KeyformCell<ChannelValue>(intArrayOf(i),ChannelValue.Scalar(t))
        })
        val bs=m.blendShapes.map{b->BlendShapeBinding(b.parameterId,b.keys,b.neutralIndex,b.forms.map{v->
            v?.let{MeshForm(positionDeltas=it.positionDeltas,drawOrder=it.drawOrder,opacity=0f,
                multiplyColor=it.multiplyColor,screenColor=it.screenColor)}
        },b.limits)}
        return m.copy(blendMode=BlendMode.Screen,opacity=0f,blendShapes=bs,
            channelGrids=ChannelGrids(mapOf(FormChannel.OPACITY to grid)))
    }
}
