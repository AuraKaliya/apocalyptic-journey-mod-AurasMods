// Editor-only material contract for the native burn progression checks.
Shader "Hidden/Aura/BattlePresentationTest"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Fade ("Progress", Float) = 50
        _startY ("Origin", Float) = 0
        _canvasScale ("Scale", Float) = 1
    }
    SubShader { Pass { } }
}
