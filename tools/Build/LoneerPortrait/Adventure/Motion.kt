import io.github.psd2live.algorithms.motion.MotionCurve
import kotlin.math.*

internal const val frames=360
internal const val seconds=6f
internal const val fps=60
private fun phase(t:Double)=t*2*PI/seconds
private fun air(t:Double)=.55*sin(phase(t)-.93)+.32*sin(phase(t)*3-.73)+.13*sin(phase(t)*5+.41)
private fun inhale(t:Double)=.84*sin(phase(t)*2-.94)+.14*sin(phase(t)*4-1.67)
private fun raise(t:Double)=smooth(1.5,3.0,t)*smooth(5.34,3.86,t)
// A single fixation on the palm, led by the eyes. The return saccade
// settles before the second blink. Never swing gaze on an independent sine.
private fun gaze(t:Double)=smooth(1.05,1.23,t)*smooth(4.76,4.44,t)
private fun blink(t:Double):Double {
    fun close(center:Double,down:Double,hold:Double,up:Double):Double {
        val a=t-center
        return smooth(-down,0.0,a)*smooth(hold+up,hold,a)
    }
    return 1.0-close(1.064,.086,.040,.143)-close(4.563,.104,.046,.171)
}
private fun strength(t:Double):Double{
    val a=phase(t)
    return .33+.14*sin(3*a-.56)+.09*sin(6*a+.2)+.05*sin(9*a-1)+.36*raise(t)
}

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
    fun balance(t:Double)=.54*sin(phase(t)-.54)+.135*inhale(t)+.16*raise(t)
    fun waist(t:Double)=-.62*balance(t)+.38*inhale(t-.13)
    fun chest(t:Double)=.59*raise(t)+.46*sin(phase(t)*2+.65)-.22*air(t)
    fun head(t:Double)=.95*sin(2*phase(t)-1.26)+2.75*raise(t-.11)-.55*air(t)
    fun upper(t:Double)=-6.4*raise(t)+.85*inhale(t-.17)-.34*air(t)
    fun elbow(t:Double)=-.78*raise(t)-1.93*inhale(t+.28)+.69*sin(phase(t)*3)
    fun wrist(t:Double)=-.60*elbow(t-.11)+2.51*raise(t-.1)+.96*sin(phase(t)*3-.21)+1.56*raise(t-.32)
    add("Balance",f=::balance);add("Waist",f=::waist);add("Chest",f=::chest)
    add("Breath",f=::inhale);add("Head",f=::head)
    add("KneeLeft"){-.77*balance(it-.14)+.2*inhale(it)}
    add("KneeRight"){.70*balance(it-.21)+.17*sin(phase(it)*2)}
    fun attentive(t:Double)=.028*inhale(t+.12)+.053*gaze(t)-.029*raise(t)
    fun eye(t:Double)=blink(t)*(1.0-max(0.0,attentive(t)))
    add("EyeLOpen",1){eye(it)}
    add("EyeROpen",1){eye(it-.005)}
    add("EyeBallX",1){gaze(it)*(.65-.06*raise(it))+.046*smooth(.39,.53,it)*smooth(1.14,1.01,it)}
    add("EyeBallY",1){gaze(it)*(-.38+.20*raise(it))+.02*inhale(it)}
    // Very small expression changes. Follow the lift, then relax on the exhale.
    add("Brow",1){.36*raise(it+.06)-.21*(1-blink(it-.012))+.115*inhale(it-.12)}
    add("Lip"){.54*raise(it-.22)+.105*inhale(it-.26)}
    soft("Fringe",1.42,.66){-.135*head(it)+.45*air(it-.11)+.14*inhale(it-.21)}
    add("FreeUpper"){1.02*inhale(it-.16)+.86*sin(phase(it)+.75)}
    add("FreeElbow"){1.18*sin(2*phase(it)-1.64)-.8*air(it)}
    soft("FreeWrist",1.12){2.7*inhale(it-.25)-1.44*air(it)}
    soft("Relax",1.24){.74*sin(phase(it)*2-.68)+.2*air(it)}
    add("OfferUpper",f=::upper);add("OfferElbow",f=::elbow);add("OfferWrist",f=::wrist)
    soft("Fingers",1.46){.46*raise(it)+.32*sin(phase(it)*4)+.13*inhale(it)}
    add("Bloom"){
        val total=balance(it)+waist(it)+chest(it)+upper(it)+elbow(it)+wrist(it)
        -total+1.55*air(it)
    }
    add("Float"){.12+.46*sin(2*phase(it)-.54)+.13*sin(4*phase(it))+.25*raise(it)}
    add("Rays"){.36*sin(phase(it)*3-.21)+.22*sin(phase(it)*6)+.37*raise(it)}
    fun orbit(t:Double)=2*phase(t)+.24*sin(phase(t)-.5)+.46
    add("OrbitX"){cos(orbit(it))}
    add("OrbitY"){sin(orbit(it))}
    // Fade behind the star at conjunction. The moving reflections lag the lift.
    add("OrbitGold"){(.55+.41*raise(it-.12))*(.10+.9*cos(orbit(it)).pow(2))}
    add("OrbitIce"){(.48+.42*raise(it-.29))*(.12+.88*cos(orbit(it)).pow(2))}
    add("Radiance",1,f=::strength)
    add("Reflect",1){.05+.94*strength(it-.055)}
    add("Glass"){.07+.8*exp(-((it-3.7)/.32).pow(2))}
    add("StitchLeft"){.5+.22*sin(phase(it)*3-.84)+.15*sin(phase(it)*7)+.12*air(it)}
    add("StitchRight"){.53+.21*sin(phase(it)*4+.5)+.14*cos(phase(it)*7)+.08*inhale(it)}
    soft("Chain",1.1,.55){-1.68*balance(it)-.6*inhale(it)}
    soft("Watch",.87,.49){-1.32*inhale(it)-1.34*air(it-.25)}
    soft("CuffLeft",.93,.54){2.2*air(it)+1.66*inhale(it)}
    soft("CuffRight",.94,.58){-.51*elbow(it)+1.28*air(it)}
    soft("Veil",.84,.68){-.32*head(it)+1.35*air(it-.15)}
    soft("ManeLeft",.93,.61){2.36*air(it)-.30*head(it)}
    soft("ManeRight",.86,.62){1.89*air(it)-.48*head(it)}
    soft("TipsLeft",.76,.56){3.54*air(it-.17)+1.82*inhale(it-.15)}
    soft("TipsRight",.8,.6){2.1*air(it-.27)+1.16*inhale(it-.22)}
    soft("CurlLeft",1.09){1.04*air(it)-.78*head(it)}
    soft("CurlRight",1.16){1.12*air(it-.13)-.76*head(it)}
    soft("Wisp",1.18,.51){.52*sin(phase(it)*4)+.36*air(it-.25)}
    soft("Skirt",1.04){.62*air(it)+.28*inhale(it)}
    soft("Lining",.66){.83*air(it)+.24*inhale(it)}
    for((s,k) in listOf("Left" to -1.0,"Right" to 1.0)){
        val tau=if(k<0).0 else .23
        soft("Sash"+s,1.03,.58){1.22*air(it-tau)-k*.8*inhale(it)}
        soft("Tail"+s,.83,.52){2.4*air(it-tau-.17)-k*1.3*inhale(it-.27)}
        soft("Coat"+s,.82,.67){1.42*air(it-tau)-k*1.0*inhale(it-.08)}
        soft("Hem"+s,.68,.61){2.1*air(it-tau-.15)-k*.95*sin(3*phase(it)-.74)}
        soft("Ivory"+s,.76,.64){1.11*air(it-tau-.13)-k*.72*inhale(it-.11)}
    }
    soft("Flutter",.98,.56){.67*sin(3*phase(it)-.6)+.26*air(it)}
    return tracks
}
