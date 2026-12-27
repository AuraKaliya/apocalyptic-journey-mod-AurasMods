import io.github.psd2live.rig.model.*
import java.awt.image.BufferedImage
import kotlin.math.*

internal object Eyes {
    private fun ease(a:Double,b:Double,x:Double):Double {
        val t=((x-a)/(b-a)).coerceIn(0.0,1.0)
        return t*t*(3-2*t)
    }
    // Scanlines of the actual pixel master. Split lashes from irises so the
    // upward glance can continue while the eyes are closing.
    private class Lid(val side:String,val x0:Int,val y:Int,val pupil:Int,val rows:List<IntRange>){
        val left=side=="L"
        fun rim(x:Double):Double{
            val d=(x-pupil)/12.0
            return y+4.0+3.3*d*d+(if(left)-.62 else .55)*d
        }
        fun close(x:Double)=y+13.2-3.1*((x-pupil)/14.0).pow(2)
    }
    private val right=Lid("R",497,241,518,
        List(3){506..523}+List(4){500..527}+List(4){504..528}+List(4){505..525}+List(3){509..525})
    private val left=Lid("L",548,247,561,
        List(2){558..569}+List(3){554..570}+List(4){552..571}+List(5){549..567}+List(3){554..563})
    fun cut(image:BufferedImage,src:IntArray):List<Plate> = listOf(right,left).flatMap{e->
        val w=if(e.left)28 else 36
        fun paint(kind:String)=raster("Eye"+kind+e.side,e.x0,e.y-1,w,23){x,y->
            val j=y-e.y
            if(j !in e.rows.indices || x !in e.rows[j])0 else{
                val v=image.getRGB(x,y)
                val lash=if(e.left) j<=5 || x>=564&&j<=9 || x<=553&&j<=8
                    else j<=6 || x<508&&j<=11 || x>=525&&j<=9
                val iris=if(e.left)x in 553..563 else x in 512..524
                val lower=if(e.left) j>=13&&x in 554..563 else j>=15&&x in 509..525
                when(kind){
                    "White"->when {
                        lower->v
                        j<=4 || j>=15 || (e.left&&x>566) || (!e.left&&x<506)->0
                        iris||lash->0xfffff6ef.toInt()
                        else->v
                    }
                    "Iris"->if(iris&&j>=5&&!lower) v else 0
                    else->if(lash)v else 0
                }
            }
        }
        val pieces=listOf(paint("White"),paint("Iris"),paint("Upper"))
        for((dy,xs) in e.rows.withIndex())for(x in xs){
            val y=e.y+dy
            src[y*1024+x]=if(e.left&&x>=568)image.getRGB(x,245)
                else if(!e.left&&x<=503)image.getRGB(x,253)
                else if(e.left)0xffffe6d5.toInt() else 0xffffe7d4.toInt()
        }
        pieces
    }
    fun bind(id:String,m:Drawable,original:DrawableMesh,ox:Int,oy:Int,find:(String)->Drawable):Drawable {
        val xy=original.positions
        val local=m.mesh!!.positions
        val len=hypot(xy[2]-xy[0],xy[3]-xy[1])
        val cs=(local[2]-local[0])/len
        val sn=(local[3]-local[1])/len
        check(abs(hypot(cs,sn)-1f)<.001f)
        fun delta(move:(Double,Double)->Pair<Double,Double>):MeshDeltaForm{
            val d=FloatArray(xy.size)
            for(j in xy.indices step 2){
                val (x,y)=move(xy[j].toDouble()-ox,xy[j+1].toDouble()-oy)
                d[j]=(cs*x-sn*y).toFloat()
                d[j+1]=(sn*x+cs*y).toFloat()
            }
            return MeshDeltaForm(d)
        }
        val keys=floatArrayOf(-1f,0f,1f)
        val e=if(id.endsWith("L"))left else right
        val open=ParameterId("ParamEye"+e.side+"Open")
        // Outside an axis range the runtime falls back to its rest value. Include exact endpoints.
        fun fade(start:Float,stop:Float):ChannelGrids {
            val steps=listOf(0f,start,stop,1f).distinct().toFloatArray()
            return ChannelGrids(mapOf(FormChannel.OPACITY to
                KeyformGrid(listOf(KeyformAxis(open,steps)),steps.mapIndexed{i,k->
                    KeyformCell<ChannelValue>(intArrayOf(i),ChannelValue.Scalar(if(k<=start)0f else 1f))})))
        }
        if(id.startsWith("EyeIris")){
            val axes=listOf("ParamEyeBallX","ParamEyeBallY").map{KeyformAxis(ParameterId(it),keys)}
            val forms=keys.indices.flatMap{i->keys.indices.map{j->
                val du=keys[i]*(if(e.left)1.96 else 2.16)
                val dv=-keys[j]*1.48
                KeyformCell(intArrayOf(i,j),delta{_,_->(du-.10*dv) to (.10*du+dv)})
            }}
            return m.copy(maskedBy=listOf(find("EyeWhite"+e.side).id),invertMask=false,
                geometryGrid=KeyformGrid(axes,forms),channelGrids=fade(.005f,.094f))
        }
        val aperture=floatArrayOf(0f,.15f,.40f,.70f,1f)
        val axis=KeyformAxis(open,aperture)
        val forms=aperture.mapIndexed{i,a->
            val s=1.0-a
            KeyformCell(intArrayOf(i),delta{x,y->
                val top=e.rim(x);val c=e.close(x)
                val taper=if(e.left)ease(557.0,552.0,x) else ease(523.0,528.0,x)
                val fall=c-top
                val movement=when{
                    id.startsWith("EyeWhite")->{
                        // Meet just underneath the lash. Never let an iris flatten with the white of the eye.
                        (c-y)*.987
                    }
                    else -> fall-(y-top)*(.53+.21*taper)
                }
                val tip=if(e.left)ease(566.0,572.0,x) else -ease(507.0,500.0,x)
                val slide=if(id.startsWith("EyeUpper"))(.35*tip+(if(e.left).54 else -.54)*taper)*s else 0.0
                slide to movement*s
            })
        }
        val channels=when{
            id.startsWith("EyeWhite")->fade(.0f,.16f)
            else->m.channelGrids
        }
        return m.copy(geometryGrid=KeyformGrid(listOf(axis),forms),channelGrids=channels)
    }
}
