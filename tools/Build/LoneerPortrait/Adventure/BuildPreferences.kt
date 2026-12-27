import java.util.prefs.PreferencesFactory
import java.util.prefs.AbstractPreferences

// Keep headless builds independent of the interactive editor's saved preferences.
class BuildPreferences: PreferencesFactory {
    private val user=Node(null,"")
    private val system=Node(null,"")
    override fun userRoot():AbstractPreferences=user
    override fun systemRoot():AbstractPreferences=system
    private class Node(val up:Node?,val key:String):AbstractPreferences(up,key){
        val values=mutableMapOf<String,String>()
        val nodes=mutableMapOf<String,Node>()
        override fun getSpi(k:String):String?=values[k]
        override fun putSpi(k:String,v:String){values[k]=v}
        override fun removeSpi(k:String){values.remove(k)}
        override fun keysSpi()=values.keys.toTypedArray()
        override fun childrenNamesSpi()=nodes.keys.toTypedArray()
        override fun childSpi(name:String):AbstractPreferences=nodes.getOrPut(name){Node(this,name)}
        override fun removeNodeSpi(){up?.nodes?.remove(key)}
        override fun syncSpi()=Unit
        override fun flushSpi()=Unit
    }
}
