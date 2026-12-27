import io.github.psd2live.algorithms.motion.MotionCurve
import kotlin.math.*

internal const val frames=360
internal const val seconds=6f
internal const val fps=60
private fun phase(t:Double)=t*2*PI/seconds
private fun air(t:Double)=.55*sin(phase(t)-.93)+.32*sin(phase(t)*3-.73)+.13*sin(phase(t)*5+.41)
private fun inhale(t:Double)=.84*sin(phase(t)*2-.94)+.14*sin(phase(t)*4-1.67)
// Hands lift into a single wave. Head and shoulders settle first, ribbons last.
private fun rise(t:Double)=smooth(1.18,2.66,t)*smooth(5.13,3.16,t)
private fun crest(t:Double)=smooth(1.72,2.78,t)*smooth(4.19,2.87,t)
// Critically damped and underdamped responses are sampled after four warm-up periods.
// The result is baked once to editable local channels. No runtime physics is required.
private fun follow(hz:Double,zeta:Double,target:(Double)->Double):DoubleArray{
    val count=frames*2
    val out=DoubleArray(frames)
    var x=target(0.0);var v=0.0
    val w=2*PI*hz
    for(i in -4*count until count){
        val t=((i+count*4)%count)/120.0
        val a=w*w*(target(t)-x)-2*zeta*w*v
        v+=a/120.0;x+=v/120.0
        if(i>=0&&i%2==0)out[i/2]=x
    }
    return out
}
internal fun animation():List<MotionCurve>{
    val tracks=mutableListOf<MotionCurve>()
    fun add(id:String,step:Int=2,f:(Double)->Double){
        val samples=List(frames+1){f(it%frames/60.0).toFloat()}
        check(samples.all{it.isFinite()})
        tracks+=curve("Param"+id,samples,step)
    }
    fun soft(id:String,hz:Double,damp:Double=.69,f:(Double)->Double){
        val a=follow(hz,damp,f)
        add(id){a[(it*60).roundToInt()%frames]}
    }
    fun tide(t:Double)=.75*sin(phase(t)*2-1.07)+.19*sin(phase(t)-1.01)
    fun balance(t:Double)=.46*sin(phase(t)-.54)+.21*tide(t)+.16*rise(t)
    fun chest(t:Double)=.56*rise(t)+.48*inhale(t)-.27*air(t)
    fun head(t:Double)=.61*inhale(t-.17)-2.27*rise(t-.08)-.54*air(t)-.9*crest(t)
    fun impulse(t:Double)=head(t)-head(t-.12)
    add("Breath",f=::tide);add("Balance",f=::balance);add("Chest",f=::chest)
    add("Sigh",f=::inhale);add("Head",f=::head)
    add("Lash"){.48*rise(it)+.26*crest(it+.2)+.17*inhale(it)}
    add("Lip"){.54*rise(it-.29)+.26*crest(it-.35)+.15*inhale(it)}
    soft("Fringe",2.14){.48*air(it)+.13*head(it)}
    soft("WingLeft",1.92){-1.54*inhale(it)-1.91*crest(it)-.68*impulse(it)}
    soft("WingRight",1.75){1.73*inhale(it-.1)+1.93*crest(it)-.72*impulse(it)}
    soft("Stream",1.14){4.98*air(it-.26)-.58*head(it)}
    soft("ManeLeft",1.04){2.36*air(it)-.73*head(it)-.81*impulse(it)}
    soft("TipsLeft",.87,.59){4.5*air(it-.33)-.66*head(it-.11)-1.61*impulse(it-.07)}
    soft("ManeRight",1.13){2.19*air(it-.16)-.81*head(it)-.75*impulse(it)}
    soft("TipsRight",.82,.60){4.19*air(it-.51)-.53*head(it-.3)-1.45*impulse(it-.11)}
    soft("LockLeft",1.52){1.37*air(it)-.62*head(it)}
    soft("LockRight",1.56){1.33*air(it-.21)-.79*head(it)}
    soft("Wisp",1.78){.72*air(it-.04)}
    fun reach(t:Double)=.4*tide(t-.1)+.42*rise(t)+.32*crest(t)
    add("LowShoulder"){2.85*reach(it)}
    add("HighShoulder"){-1.97*reach(it-.15)}
    add("LowElbow"){3.96*reach(it-.21)+.45*air(it)}
    add("HighElbow"){4.58*reach(it-.28)+1.18*inhale(it)}
    soft("LowHand",1.63){-4.03*reach(it)+2.31*air(it)}
    soft("HighHand",1.77){-4.2*reach(it-.24)-1.26*tide(it)}
    soft("Fingers",2.16){.53*reach(it-.27)+.24*sin(phase(it)*3+.1)}
    soft("WaistBow",1.27){2.67*air(it-.16)+.93*tide(it)}
    soft("SkirtLeft",1.07){1.69*air(it)-.82*tide(it)}
    soft("SkirtRight",.96){1.81*air(it-.28)+.86*tide(it-.18)}
    soft("TailLeft",.75){3.61*air(it-.4)-1.4*tide(it)}
    soft("TailRight",.79){4.07*air(it-.64)+1.18*tide(it)}
    soft("Flutter",1.1){.69*air(it)+.17*inhale(it)}
    soft("NearHip",1.37){-.78*balance(it)-.49*tide(it)}
    soft("NearKnee",1.02){-.94*tide(it-.14)-.52*crest(it)}
    soft("NearAnkle",1.28){1.83*tide(it-.21)+1.18*air(it)}
    soft("NearTie",.9){4.16*air(it-.43)-2.34*tide(it)}
    soft("FarHip",1.25){-.68*balance(it)+.47*tide(it)}
    soft("FarKnee",1.03){.83*tide(it-.23)-.57*air(it)}
    soft("FarAnkle",1.21){-1.89*tide(it-.36)+1.05*air(it)}
    soft("FarTie",.9){5.14*air(it-.58)+1.91*tide(it)}
    add("Moon"){.81*sin(phase(it)-.24)-.16*tide(it)}
    for((i,id) in Light.names.keys.withIndex())add(id){t->
        val a=phase(t)
        .07+.43*((1+cos(2*a-.87*i))/2).pow(5)+.14*((1+sin(3*a+.37*i))/2).pow(4)+.25*crest(t-.12*i)
    }
    return tracks
}
