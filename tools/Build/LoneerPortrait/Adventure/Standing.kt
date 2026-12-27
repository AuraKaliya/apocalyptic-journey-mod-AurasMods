import io.github.psd2live.rig.model.*

// Used by the two planted poses. The closed-eye floating pose moves its feet
// with the skeleton and has no independent iris or eye-white surfaces.
internal fun bodyMotion()=motionAxis("Breath",0f,0f,0f,-4.5f)
internal fun bindPart(id:String,raw:Drawable,source:DrawableMesh,find:(String)->Drawable,skin:()->Drawable):Drawable{
    if(id.startsWith("Leg")||id.startsWith("Foot"))return support(id,raw,source)
    val fixed=skin()
    return if(id.startsWith("Eye"))Eyes.bind(id,fixed,source,0,0,find) else Light.bind(id,fixed)
}
