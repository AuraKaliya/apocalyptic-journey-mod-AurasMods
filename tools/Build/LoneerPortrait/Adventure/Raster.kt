import java.awt.geom.Path2D
import java.awt.image.BufferedImage
import java.awt.RenderingHints
import java.nio.file.Files
import javax.imageio.ImageIO
import kotlin.math.*

// Pixel positions in the supplied, unscaled originals. Layer labels are in screen space.
internal fun path(s:String):Path2D.Double {
    val a=s.trim().split(Regex("\\s+"));var i=0
    fun d()=a[i++].toDouble()
    return Path2D.Double().apply {
        moveTo(d(),d())
        while(i<a.size) when(a[i]){
            "C"->{i++;curveTo(d(),d(),d(),d(),d(),d())}
            "Q"->{i++;quadTo(d(),d(),d(),d())}
            else->lineTo(d(),d())
        }
        closePath()
    }
}
internal fun raster(id:String,x:Int,y:Int,w:Int,h:Int,read:(Int,Int)->Int):Plate{
    val rgba=ByteArray(w*h*4)
    for(j in 0 until h)for(i in 0 until w){
        val v=read(x+i,y+j);val k=(i+j*w)*4
        rgba[k]=(v ushr 16).toByte();rgba[k+1]=(v ushr 8).toByte()
        rgba[k+2]=v.toByte();rgba[k+3]=(v ushr 24).toByte()
    }
    return Plate(id,x,y,w,h,rgba)
}
internal fun mean(a:Int,b:Int,c:Int,d:Int):Int{
    val rb=((a and 0xff00ff)+(b and 0xff00ff)+(c and 0xff00ff)+(d and 0xff00ff)+0x20002) ushr 2
    val g=((a and 0xff00)+(b and 0xff00)+(c and 0xff00)+(d and 0xff00)+0x200) ushr 2
    return -16777216 or (rb and 0xff00ff) or (g and 0xff00)
}
internal class Canvas(val im:BufferedImage){
    val w=im.width;val h=im.height
    val src=im.getRGB(0,0,w,h,null,0,w)
    val occupied=IntArray(w*h)
    val parts=mutableListOf<String>()
    val depths=mutableListOf<Int>()
    fun mask(shape:Path2D.Double,write:(Int,Int)->Unit){
        val b=shape.bounds
        for(y in max(0,b.y)..min(h-1,b.y+b.height))for(x in max(0,b.x)..min(w-1,b.x+b.width))
            if(shape.contains(x+.5,y+.5))write(x,y)
    }
    fun mark(name:String,overlap:Int,vararg outline:String){
        parts+=name;depths+=overlap
        for(s in outline)mask(path(s)){x,y->val i=y*w+x;if(occupied[i]==0)occupied[i]=parts.size}
    }
    fun plates():List<Plate>{
        val used=IntArray(w*h)
        for(i in src.indices) if((src[i] ushr 24)>0){
            check(occupied[i]!=0){"Unassigned at ${i%w},${i/w}"}
            used[i]=occupied[i]
        }
        return parts.indices.reversed().map {k->
            val n=k+1;val depth=depths[k]
            var x0=w;var x1=0;var y0=h;var y1=0
            for(i in used.indices)if(used[i]==n){
                x0=min(x0,i%w);x1=max(x1,i%w);y0=min(y0,i/w);y1=max(y1,i/w)
            }
            check(x1>x0){"Empty ${parts[k]}"}
            val l=max(0,x0-2-depth);val t=max(0,y0-2-depth)
            val rw=min(w,x1+depth+3)-l;val rh=min(h,y1+depth+3)-t
            val paint=IntArray(rw*rh);val dist=IntArray(paint.size){-1}
            val queue=IntArray(paint.size);var first=0;var last=0
            for(j in 0 until rh)for(i in 0 until rw){
                val u=(t+j)*w+l+i;val z=j*rw+i
                if(used[u]==n){
                    paint[z]=src[u];dist[z]=0
                    if((src[u] ushr 24)>204)queue[last++]=z
                }
                // Extending only under foreground avoids a second exterior silhouette.
                else {
                    val under=underlap(parts[k],l+i,t+j)
                    if(used[u]==0||used[u]>n||(src[u] ushr 24)<(if(under)125 else 254))dist[z]=-2
                }
            }
            val offsets=intArrayOf(1,-1,rw,-rw,rw+1,rw-1,1-rw,-1-rw)
            val stop=last
            while(first<last){
                val z=queue[first++]
                if(dist[z]>=depth)continue
                for(d in offsets){
                    val u=z+d
                    if(u<0||u>=paint.size||dist[u]!=-1||u%rw==0||u%rw==rw-1||u<rw||u>=paint.size-rw)continue
                    dist[u]=dist[z]+1;queue[last++]=u
                    val behind=z-d*2
                    val donor=if(dist[z]==0&&behind in paint.indices&&dist[behind]==0)behind else z
                    paint[u]=paint[donor] or -16777216
                }
            }
            repeat(9){
                for(i in stop until last){
                    val z=queue[i]
                    fun read(j:Int)=if(dist[j]>=0)paint[j] else paint[z]
                    paint[z]=mean(read(z-1),read(z+1),read(z+rw),read(z-rw))
                }
            }
            raster(parts[k],l,t,rw,rh){x,y->
                val z=(y-t)*rw+x-l
                if(dist[z]>0 && trim(parts[k],x,y,dist[z]))0 else paint[z]
            }
        }
    }
}
internal fun savePlates(parts:List<Plate>,name:String){
    val dir=root.resolve("layers").resolve(name);Files.createDirectories(dir)
    for(l in parts)png(bitmap(l),dir.resolve(l.id+".png"))
    Files.writeString(dir.resolve("layers.csv"),"id,x,y,width,height\n"+parts.joinToString("\n"){it.id+","+it.x+","+it.y+","+it.w+","+it.h})
}
