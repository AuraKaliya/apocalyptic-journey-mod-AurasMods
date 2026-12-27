import io.github.psd2live.rig.model.*
import kotlin.math.*

internal object Light {
    private val carrier=mapOf("PalmLight" to "OfferHand","CuffLight" to "OfferSleeve",
        "StitchLeft" to "CoatLeft","StitchRight" to "CoatRight","LightAura" to "Star",
        "CheekLight" to "Head","WatchGlass" to "Watch","OrbitGold" to "Star","OrbitIce" to "Star")
    fun carrier(name:String)=carrier[name]?:name
    fun layers(source:List<Plate>):List<Plate> = source.flatMap{p->
        fun bell(x:Double,y:Double,w:Double,h:Double)=exp(-x*x/(w*w)-y*y/(h*h))
        if(p.id=="Star"){
            val halo=raster("LightAura",661,218,178,176){x,y->
                val g=bell(x-748.0,y-303.0,30.0,31.0)+.27*bell(x-748.0,y-302.0,53.0,53.0)
                val roll=smooth(0.0,17.0,min(min(x-661,838-x),min(y-218,393-y)).toDouble())
                ((g*roll*165).roundToInt() shl 24) or 0xbaeaff
            }
            // Two tiny four-point lights share the hand's actual kinematic chain.
            // Their axes and exposure remain editable in the native project.
            fun mote(id:String,size:Double,tint:Int)=raster(id,736,290,25,25){x,y->
                val dx=abs(x-748.0)/size
                val dy=abs(y-302.0)/size
                val core=max(0.0,1.0-min(dx*3.7+dy,dx*1.45+dy*4.4))
                val a=min(1.0,core*2.25+.42*exp(-3.7*(dx*dx+dy*dy)))
                ((a*255).roundToInt() shl 24) or (if(core>.36)0xfffce7 else tint)
            }
            listOf(halo,mote("OrbitGold",9.0,0xffd57d),mote("OrbitIce",6.7,0xa9e6ff),p)
        }else{
            val id=carrier.entries.firstOrNull{it.value==p.id}?.key
            if(id==null)listOf(p) else{
                val light=raster(id,p.x,p.y,p.w,p.h){x,y->
                    val i=((y-p.y)*p.w+x-p.x)*4
                    val a=p.rgba[i+3].toInt() and 255
                    val red=p.rgba[i].toInt() and 255
                    val blue=p.rgba[i+2].toInt() and 255
                    val f=when(id){
                        "PalmLight"->.71*bell(x-749.0,y-355.0,46.0,34.0)
                        "CuffLight"->.55*bell(x-710.0,y-374.0,54.0,67.0)
                        "CheekLight"->.31*bell(x-552.0,y-248.0,26.0,21.0)
                        "WatchGlass"->.84*bell(x-572.0,y-507.0,9.0,8.0)
                        else->{
                            val gold=smooth(0.0,39.0,(red-blue).toDouble())
                            val d=if(id=="StitchLeft")x-332.0 else x-707.0
                            gold*bell(d,y-716.0,89.0,145.0)*(.71+.29*sin(x*.15+y*.082))
                        }
                    }
                    ((a*f).roundToInt() shl 24) or 0xffefb5
                }
                listOf(p,light)
            }
        }
    }
    fun bind(id:String,m:Drawable):Drawable{
        val param=when(id){
            "PalmLight","CuffLight","CheekLight"->"ParamReflect"
            "LightAura","Star"->"ParamRadiance"
            "OrbitGold","OrbitIce"->"Param"+id
            "StitchLeft","StitchRight"->"Param"+id
            "WatchGlass"->"ParamGlass"
            else->return m
        }
        val overlay=id in carrier
        val opacity=if(overlay)0f else m.opacity
        val keys=floatArrayOf(0f,.5f,1f)
        val channel=if(overlay)FormChannel.OPACITY else FormChannel.SCREEN_COLOR
        val grid=KeyformGrid(listOf(axis(param,*keys)),keys.mapIndexed{i,t->
            val v=if(overlay)ChannelValue.Scalar(t) else ChannelValue.Color(ColorRgb(.14f*t,.29f*t,.13f*t))
            KeyformCell<ChannelValue>(intArrayOf(i),v)
        })
        val channels=mutableMapOf(channel to grid)
        val bs=m.blendShapes.map{b->BlendShapeBinding(b.parameterId,b.keys,b.neutralIndex,b.forms.map{v->
            v?.let{MeshForm(positionDeltas=it.positionDeltas,drawOrder=it.drawOrder,opacity=opacity,
                multiplyColor=it.multiplyColor,screenColor=it.screenColor)}
        },b.limits)}
        return m.copy(blendMode=if(overlay)BlendMode.Screen else m.blendMode,opacity=opacity,blendShapes=bs,
            channelGrids=ChannelGrids(channels))
    }
}
