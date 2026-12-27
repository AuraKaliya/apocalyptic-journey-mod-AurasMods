import io.github.psd2live.document.*
import io.github.psd2live.rig.model.*
import kotlin.math.*

// Share a parent space across every cut in a continuous piece of cloth.
// The generic fitter can choose two different dominant bones either side of a split.
// In the native editor these correctives are independent, keyed blend shapes. They use
// the same weight rows as the authored skeleton, including the inverse influence of
// parent rotation on partially pinned vertices. No per-frame image sequence.
internal object ClothBinding {
    fun bind(id:String,m:Drawable,source:DrawableMesh,rows:List<Map<Int,Float>>,
             joints:List<Joint>,bones:List<SkeletonBone>,active:Set<String>,ox:Int,oy:Int):Drawable {
        var base=carrierBone(id,rows)
        while(base>=0 && bones[base].deformerId !in active)base=joints[base].parent
        check(base>=0){"No cloth reference on "+id}
        val b=joints[base]
        val x=source.positions
        val xy=FloatArray(x.size)
        val theta=atan2((b.ty-b.y).toDouble(),(b.tx-b.x).toDouble())+PI*.5
        val c=cos(theta);val s=sin(theta)
        for(i in x.indices step 2){
            val u=x[i]-ox-b.x;val v=x[i+1]-oy-b.y
            xy[i]=(c*u+s*v).toFloat()
            xy[i+1]=(-s*u+c*v).toFloat()
        }
        fun path(k:Int):Set<Int>{
            val out=linkedSetOf<Int>()
            var i=k
            while(i>=0){out+=i;i=joints[i].parent}
            return out
        }
        val ancestors=rows.flatMap{it.keys}.distinct().associateWith{path(it)}
        val anchor=path(base)
        val axes=(ancestors.values.flatten()+anchor).distinct().sorted()
        val shapes=mutableListOf<BlendShapeBinding<MeshForm>>()
        fun bindAxis(name:String,keys:FloatArray,coords:List<FloatArray>){
            val forms=coords.map{MeshForm(positionDeltas=it,drawOrder=m.drawOrder,opacity=m.opacity,multiplyColor=m.multiplyColor,screenColor=m.screenColor)}
            shapes+=BlendShapeBinding(ParameterId(name),keys,keys.size/2,forms)
        }
        for(k in axes){
            val over=k in anchor
            val f=DoubleArray(rows.size){i->
                var w=0.0
                for((j,p) in rows[i])if(k in ancestors.getValue(j))w+=p
                w.coerceIn(0.0,1.0)-(if(over)1.0 else 0.0)
            }
            if(f.all{abs(it)<.0001})continue
            val j=joints[k]
            val limit=bones[k].maxAngle
            val keys=when{
                limit>18->floatArrayOf(-limit,-12f,-6f,0f,6f,12f,limit)
                limit>9->floatArrayOf(-limit,-5f,0f,5f,limit)
                else->floatArrayOf(-limit,-limit*.5f,0f,limit*.5f,limit)
            }
            bindAxis("Param"+j.id,keys,keys.map{a->
                val deltas=FloatArray(x.size)
                val angle=PI*a/180.0
                val t=if(over)-angle else angle
                val cs=cos(t)-1;val sn=sin(t)
                for(i in f.indices){
                    val factor=if(over)-f[i] else f[i]
                    if(factor<.00001)continue
                    val u=x[2*i]-ox-j.x;val v=x[2*i+1]-oy-j.y
                    val dx=factor*(cs*u-sn*v);val dy=factor*(sn*u+cs*v)
                    deltas[2*i]=(c*dx+s*dy).toFloat()
                    deltas[2*i+1]=(-s*dx+c*dy).toFloat()
                }
                deltas
            })
        }
        // Edge motion is authored in the source painting's coordinates, then expressed in bone space.
        fun drift(param:String,shift:(Double,Double)->Pair<Double,Double>){
            val v=FloatArray(x.size)
            for(i in v.indices step 2){
                val (dx,dy)=shift(x[i].toDouble()-ox,x[i+1].toDouble()-oy)
                v[i]=(c*dx+s*dy).toFloat()
                v[i+1]=(-s*dx+c*dy).toFloat()
            }
            bindAxis("Param"+param,axis3,axis3.map{a->FloatArray(v.size){v[it]*a}})
        }
        correctiveFields(id,::drift)
        return m.copy(parentDeformerId=DeformerId(bones[base].deformerId),
            mesh=DrawableMesh(xy,source.uvs,source.indices),geometryGrid=null,blendShapes=shapes)
    }
}
