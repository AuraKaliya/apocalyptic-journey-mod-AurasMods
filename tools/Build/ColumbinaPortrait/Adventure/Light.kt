import io.github.psd2live.rig.model.*
import kotlin.math.*

internal object Light{
    private val accents=mapOf("Rim" to "Moon","Crescent" to "Gem","Stardust" to "Skirt",
        "Dew" to "Knot","FeatherL" to "WingLeft","FeatherR" to "WingRight")
    val names=mapOf("Rim" to "弦月微光","Crescent" to "胸前新月","Stardust" to "裙裾星点",
        "Dew" to "水滴","FeatherL" to "左羽流光","FeatherR" to "右羽流光")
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
                    "Rim"->.30*smooth(147.0,233.0,b.toDouble())*(.62+.37*cos(y*.019-x*.012))
                    "Crescent"->smooth(8.0,53.0,(b-r).toDouble())
                    "Dew"->exp(-((x-463.0).pow(2)+(y-405.0).pow(2))/63)
                    "Stardust"->smooth(152.0,228.0,r.toDouble())*smooth(106.0,162.0,abs(x-495.0))*(.5+.49*cos(x*.143-y*.13))
                    else->.6*smooth(144.0,245.0,r.toDouble())*(.52+.46*cos(y*.076+x*.032))
                }
                ((a*f).roundToInt() shl 24) or (if(id=="Crescent")0x6dfaff else if(id=="Stardust")0xdbd2ff else 0xafedff)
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
