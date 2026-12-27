import io.github.psd2live.rig.model.*
import java.awt.image.BufferedImage
import kotlin.math.*

internal object Eyes {
    private fun ease(a:Double,b:Double,x:Double):Double {
        val t=((x-a)/(b-a)).coerceIn(0.0,1.0)
        return t*t*(3-2*t)
    }
    private fun mix(a:Double,b:Double,t:Double)=a+(b-a)*t
    private fun rgba(rgb:Int,v:Double)=(rgb and 0xffffff) or ((255*v.coerceIn(0.0,1.0)).roundToInt() shl 24)
    private fun tint(a:Int,b:Int,t:Double):Int {
        fun component(shift:Int)=mix((a ushr shift and 255).toDouble(),(b ushr shift and 255).toDouble(),t.coerceIn(0.0,1.0)).roundToInt() shl shift
        return component(16) or component(8) or component(0)
    }
    // The small source is already painted and shaded. Keep the actual ink, iris
    // edges and negative space intact. Intervals are inclusive, per scanline, in
    // the original 1024 canvas. L and R are anatomical sides.
    private class Spans(val y0:Int,vararg val runs:Int) {
        val y1=y0+runs.size/2-1
        init { require(runs.size%2==0) }
        fun lo(y:Int)=runs[2*(y-y0).coerceIn(0,y1-y0)]
        fun hi(y:Int)=runs[2*(y-y0).coerceIn(0,y1-y0)+1]
        fun has(x:Int,y:Int)=y in y0..y1 && x in lo(y)..hi(y)
    }
    private class Lid(val side:String, val x0:Int, val y0:Int, val w:Int,
                      val white:Spans,val iris:Spans,val upper:Spans,val lower:Spans,val fold:Spans,
                      val x:DoubleArray,val top:DoubleArray,val shut:DoubleArray) {
        val left=side=="L"
        fun sample(row:DoubleArray,u:Double):Double {
            val i=(x.indexOfFirst{it>=u}.let{if(it<0)x.lastIndex else it}-1).coerceAtLeast(0)
            val t=((u-x[i])/(x[i+1]-x[i])).coerceIn(0.0,1.0)
            fun slope(j:Int):Double {
                val a=max(0,j-1);val b=min(x.lastIndex,j+1)
                return (row[b]-row[a])/(x[b]-x[a])
            }
            val d=x[i+1]-x[i]
            return mix(row[i],row[i+1],t*t*(3-2*t))+d*t*(1-t)*((1-t)*slope(i)-t*slope(i+1))
        }
        fun rim(u:Double)=sample(top,u)
        fun close(u:Double)=sample(shut,u)
        // Reflect the differing widths of the two temples without treating
        // the distant eye as a scaled duplicate.
        fun socket(u:Double,v:Double):Int {
            val t=if(left)ease(546.0,558.0,u) else ease(508.0,488.0,u)
            val cheek=tint(if(left)0xffe7e3 else 0xffe9e1,if(left)0xffcdc4 else 0xf9c6bb,t)
            val rose=if(left)0xf2a7a2 else 0xe9a6a3
            return tint(cheek,rose,(.22+.12*t)*ease(close(u)+3.0,rim(u)-3.5,v))
        }
    }
    private val right=Lid("R",480,214,40,
        Spans(222,494,508, 493,510, 492,511, 492,512, 492,513, 492,514, 492,515,
            493,515, 493,514, 494,513, 495,512, 496,511, 497,510),
        Spans(221,498,510, 498,510, 498,510, 498,510, 497,510, 497,510, 497,510,
            497,510, 497,510, 498,510, 498,509, 498,509, 498,509, 498,508),
        Spans(219,492,511, 491,511, 487,512, 482,513, 482,494, 485,493, 488,491),
        Spans(224,487,493, 487,493, 488,492, 489,492, 490,492, 491,493, 492,493, 492,493),
        Spans(217,497,510, 498,510, 512,514, 512,514, 513,514, 514,514, 514,514),
        doubleArrayOf(482.5,486.5,490.0,494.0,498.0,503.5,508.0,511.5,514.5,516.5),
        doubleArrayOf(223.0,223.0,223.2,221.8,221.25,221.3,221.5,222.3,225.2,227.7),
        doubleArrayOf(226.8,228.8,230.7,231.8,232.7,233.3,233.0,232.15,230.4,228.9))
    private val left=Lid("L",535,219,29,
        Spans(227,542,553, 541,554, 540,555, 540,555, 540,555, 539,555, 539,554,
            539,554, 540,553, 540,553, 540,552, 541,551, 541,550),
        Spans(226,541,550, 541,550, 541,550, 541,550, 541,550, 541,550, 541,550,
            541,550, 541,550, 541,550, 541,550, 541,550, 541,549, 542,549),
        Spans(224,544,554, 543,557, 540,557, 540,559, 540,541, 539,540, 538,540, 538,539),
        Spans(230,555,560, 555,558, 554,557, 554,557, 553,556, 552,555, 553,554),
        Spans(222,545,551, 545,551),
        doubleArrayOf(537.5,539.5,541.0,544.5,547.5,550.5,554.5,557.0,559.0,561.5),
        doubleArrayOf(231.0,230.1,227.9,226.7,226.45,226.7,227.2,227.8,228.7,230.3),
        doubleArrayOf(232.3,233.3,234.6,235.8,236.25,236.2,235.6,234.6,233.3,231.5))

    // The inner return of the top lash is separated by the pupil on these rows.
    private fun lash(e:Lid,x:Int,y:Int):Boolean = e.upper.has(x,y) || if(e.left) when(y){
        228->x in 542..559
        229->x in 551..560
        230->x in 553..555
        else->false
    } else when(y){
        223->x in 495..513
        224->x in 510..513
        225->x in 511..514
        226->x in 513..515
        227->x in 513..515
        else->false
    }
    fun cut(image:BufferedImage,src:IntArray):List<Plate> = listOf(right,left).flatMap{e->
        val side=e.side
        fun original(x:Int,y:Int)=image.getRGB(x,y)
        fun skin(x:Int,y:Int):Int {
            val u=x+.5;val v=y+.5
            val base=e.socket(u,v)
            // At the sideburn leave a continuous strip of hair behind the lash tip.
            val edge=if(e.left)ease(555.2,560.0,u) else ease(490.5,484.5,u)
            val hair=if(e.left)original(x,if(x<558)236 else 234) else original(x,if(x<487)225 else 229)
            return rgba(tint(base,hair,edge),1.0)
        }
        fun sheet(kind:String,paint:(Int,Int)->Int)=raster("Eye"+kind+side,e.x0,e.y0,e.w,27,paint)
        val white=sheet("White"){x,y->
            if(!e.white.has(x,y))0
            else if(!e.iris.has(x,y)&&!lash(e,x,y)&&!e.lower.has(x,y))original(x,y)
            else {
                // Fill only the regions that a saccade or blink can uncover, using
                // the shaded sclera on the *same* eye at the same depth.
                val t=ease(e.rim(x+.5)+.55,e.rim(x+.5)+6.4,y+.5)
                val inner=if(e.left)ease(551.0,541.0,x+.5) else ease(497.0,512.0,x+.5)
                val shade=tint(0xb19592,0xcbb8b2,inner)
                val ivory=tint(0xf3e4db,0xfff8ee,inner)
                val bottom=ease(e.white.y1-2.0,e.white.y1+1.2,y+.5)
                rgba(tint(tint(shade,ivory,t),e.socket(x+.5,y+.5),.44*bottom),1.0)
            }
        }
        val iris=sheet("Iris"){x,y->
            if(!e.iris.has(x,y))0 else {
                val value=original(x,y)
                // Reinforce the existing central pupil and blue catchlight, using
                // one highlight on the lit side for each eye. No white lower ring.
                val dx=x-(if(e.left)546.0 else 504.2)
                val dy=y-(if(e.left)233.0 else 228.0)
                val pupil=.46*ease(2.05,.60,hypot(dx,(dy+.1)*.75))
                val glint=.68*exp(-((dx-.95).pow(2)/1.1+(dy+2.55).pow(2)/.94))
                rgba(tint(tint(value,0x253371,pupil),0xeafaff,glint),1.0)
            }
        }
        val lower=sheet("Lower"){x,y->if(e.lower.has(x,y)&&!lash(e,x,y))original(x,y) else 0}
        val upper=sheet("Upper"){x,y->if(lash(e,x,y))original(x,y) else 0}
        val fold=sheet("Fold"){x,y->if(e.fold.has(x,y))original(x,y) else 0}
        // Replace the individual contact patch only. Do not paint an oval over
        // the fringe, nose light, eyebrows or the warm shadow below the socket.
        for(x in e.x0 until e.x0+e.w)for(y in e.y0 until e.y0+27){
            val i=y*1024+x
            if(e.white.has(x,y)||lash(e,x,y)||e.lower.has(x,y)||e.fold.has(x,y))
                src[i]=skin(x,y)
            // Remove the contact shadow baked into the cheek just below the iris.
            if((!e.left&&y==235&&x in 499..509)||(e.left&&y==240&&x in 542..549))
                src[i]=original(x,y+1)
            if (!e.left&&x in 513..515 && y in 224..227 && !lash(e,x,y) && !e.white.has(x,y))
                src[i]=original(516,y)
            if (!e.left&&x in 510..512 && y in 218..219 && !e.fold.has(x,y) && !lash(e,x,y))
                src[i]=original(x,216)
        }
        listOf(white,iris,lower,upper,fold)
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
                val du=keys[i]*(if(e.left)2.32 else 2.16)
                val dv=-keys[j]*1.46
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
                val taper=if(e.left)ease(543.0,538.0,x) else ease(510.0,515.0,x)
                val fall=c-top
                val movement=when{
                    id.startsWith("EyeWhite")->{
                        // Meet just underneath the lash. Never let an iris flatten with the white of the eye.
                        (c-y)*.987
                    }
                    id.startsWith("EyeLower")->(c-y)*.75
                    id.startsWith("EyeFold")->.63*fall-(y-top)*.09
                    else -> fall-(y-top)*(.47+.28*taper)
                }
                val tip=if(e.left)ease(553.0,561.0,x) else -ease(491.0,483.0,x)
                val slide=if(id.startsWith("EyeUpper"))(.35*tip+(if(e.left).54 else -.54)*taper)*s else 0.0
                slide to movement*s
            })
        }
        val channels=when{
            id.startsWith("EyeWhite")->fade(.0f,.16f)
            id.startsWith("EyeLower")->fade(.12f,.76f)
            id.startsWith("EyeFold")->fade(.08f,.97f)
            else->m.channelGrids
        }
        return m.copy(geometryGrid=KeyformGrid(listOf(axis),forms),channelGrids=channels)
    }
}
