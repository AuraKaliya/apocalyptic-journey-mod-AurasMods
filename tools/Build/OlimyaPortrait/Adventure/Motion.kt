import io.github.psd2live.algorithms.motion.MotionCurve
import kotlin.math.*

internal const val frames=360
internal const val seconds=6f
internal const val fps=60
private fun phase(t:Double)=t*2*PI/seconds
private fun air(t:Double)=.55*sin(phase(t)-.93)+.32*sin(phase(t)*3-.73)+.13*sin(phase(t)*5+.41)
private fun inhale(t:Double)=.84*sin(phase(t)*2-.94)+.14*sin(phase(t)*4-1.67)
// The eyes arrive before the chin. A small settling tilt holds the glance
// through the smile. Both ends are flat even on delayed secondary curves.
private fun raise(t:Double)=smooth(1.29,2.69,t)*smooth(5.33,3.95,t)
private fun lift(t:Double)=smooth(1.88,2.79,t)*smooth(3.73,2.93,t)
private fun recover(t:Double)=smooth(4.45,4.83,t)*smooth(5.52,4.95,t)
// A single fixation on the distant target, led by the eyes. The return saccade
// settles before the second blink. Never swing gaze on an independent sine.
private fun gaze(t:Double)=smooth(1.05,1.23,t)*smooth(4.76,4.44,t)
private fun blink(t:Double):Double {
    fun close(center:Double,down:Double,hold:Double,up:Double):Double {
        val a=t-center
        return smooth(-down,0.0,a)*smooth(hold+up,hold,a)
    }
    return 1.0-close(1.064,.086,.040,.143)-close(4.563,.104,.046,.171)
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
    fun head(t:Double)=.69*sin(phase(t)*2-1.1)-2.36*raise(t-.08)-.36*air(t)-.76*lift(t)+.40*recover(t)
    fun impulse(t:Double)=head(t)-head(t-.12)
    add("Balance",f=::balance);add("Waist",f=::waist);add("Chest",f=::chest)
    add("Head",f=::head);add("Breath",f=::inhale)
    add("KneeLeft"){-.77*balance(it-.14)+.19*inhale(it)}
    add("KneeRight"){.71*balance(it-.21)+.16*sin(phase(it)*2)}
    add("EyeLOpen",1){blink(it)*(1-.064*raise(it))}
    add("EyeROpen",1){blink(it-.006)*(1-.038*raise(it))}
    add("EyeBallX",1){gaze(it)*(.74-.16*raise(it))-.19*smooth(.21,.55,it)*smooth(1.25,1.01,it)}
    add("EyeBallY",1){gaze(it)*(.46-.27*raise(it))+.07*inhale(it)}
    add("Brow"){.39*raise(it)+.50*lift(it+.37)-.24*(1-blink(it))+.07*inhale(it)}
    add("Lip"){.69*raise(it-.32)+.16*lift(it-.48)+.12*inhale(it)}
    soft("Fringe",2.14){.42*air(it)+.18*head(it)}
    soft("Hat",1.94){-.27*head(it)+.36*air(it)}
    soft("Tip",1.22){1.72*air(it)-.55*head(it-.22)+.56*inhale(it)}
    soft("Charm",1.34,.44){-1.4*head(it)-2.3*impulse(it)+5.52*air(it)+2.7*sin(phase(it)*3)}
    soft("Earring",1.69,.47){-1.23*head(it)-2.2*impulse(it)+2.63*sin(phase(it)*3+.6)}
    soft("Jewel",1.46,.52){-1.15*chest(it)+1.56*inhale(it)}
    soft("ManeLeft",1.04){2.16*air(it)-.71*head(it)-.82*impulse(it)}
    soft("TipsLeft",.87,.59){4.62*air(it-.33)-.82*head(it-.11)-1.61*impulse(it-.07)}
    soft("ManeRight",1.13){1.99*air(it-.16)-.81*head(it)-.75*impulse(it)}
    soft("TipsRight",.82,.60){4.19*air(it-.51)-.53*head(it-.3)-1.45*impulse(it-.11)}
    soft("LockLeft",1.52){1.37*air(it)-.62*head(it)}
    soft("LockRight",1.56){1.33*air(it-.21)-.79*head(it)}
    soft("Wisp",1.78){.72*air(it-.04)}
    // The wrists rest on the opposite upper arms. Forearms counter-rotate
    // as she draws her elbows inward, keeping both hands in contact.
    fun fold(t:Double)=.41*inhale(t)+.27*raise(t-.20)+.52*lift(t-.19)-.19*recover(t)
    add("UpperLeft"){-.57*fold(it)}
    add("UpperRight"){.58*fold(it)}
    add("FoldFront"){-.62*fold(it)}
    add("FoldBack"){.62*fold(it)}
    add("HandFront"){.91*fold(it)+.15*air(it)}
    add("HandBack"){-.75*fold(it)}
    add("Fingers"){.32*fold(it)+.18*sin(phase(it)*3+.1)+.55*lift(it-.46)-.34*recover(it-.10)}
    soft("CuffFront",1.2){1.63*fold(it-.07)+1.4*air(it)}
    soft("CuffBack",1.27){-1.47*fold(it-.11)+1.29*air(it-.22)}
    soft("CoatLeft",.92){2.32*air(it)+.7*inhale(it)}
    soft("CoatRight",.87){2.73*air(it-.4)-.53*inhale(it)}
    soft("HemLeft",.80,.66){3.92*air(it-.54)-1.09*inhale(it)+.52*lift(it-.54)}
    soft("HemRight",.76,.63){4.18*air(it-.77)+1.05*inhale(it)+.56*lift(it-.76)}
    soft("Skirt",1.51){.37*air(it)-.56*balance(it)}
    soft("Lining",.79){1.58*air(it-.28)-.41*balance(it)}
    soft("Flutter",1.09){.68*air(it-.12)+.18*inhale(it)}
    soft("BootLeft",1.52){-.85*balance(it)+.13*inhale(it)}
    soft("BootRight",1.73){.89*balance(it-.21)}
    for((i,id) in Light.names.keys.withIndex())add(id){t->
        val a=phase(t)
        .08+.46*((1+cos(2*a-.95*i))/2).pow(5)+.16*((1+sin(3*a+.31*i))/2).pow(4)+
            .25*lift(t-.15*i)
    }
    return tracks
}
