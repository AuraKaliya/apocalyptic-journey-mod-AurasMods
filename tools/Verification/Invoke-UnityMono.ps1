# Unity 的 bin/mono.exe 为 32 位。通过同一套 Unity 的 x64 嵌入库运行独立测试进程。
$ErrorActionPreference = 'Stop'
$python = 'D:/ThirdLibrary/Python/cpython-3.11.14-windows-x86_64-none/python.exe'
$runtime = 'D:/Unity/6000.0.46f1/Editor/Data/MonoBleedingEdge'
$runner = @'
import ctypes
import os
from pathlib import Path
import sys

if ctypes.sizeof(ctypes.c_void_p) != 8:
    raise SystemExit("Unity Mono needs a 64-bit Python process.")

root = Path(sys.argv[1])
with os.add_dll_directory(str(root / "EmbedRuntime")):
    posix = ctypes.CDLL(str(root / "EmbedRuntime" / "MonoPosixHelper.dll"))
    mono = ctypes.CDLL(str(root / "EmbedRuntime" / "mono-2.0-sgen.dll"))
    mono.mono_set_dirs.argtypes = (ctypes.c_char_p, ctypes.c_char_p)
    mono.mono_set_dirs.restype = None
    mono.mono_set_dirs(str(root / "lib").encode(), str(root / "etc").encode())
    arguments = [str(root / "bin" / "mono.exe"), *sys.argv[2:]]
    argv = (ctypes.c_char_p * (len(arguments) + 1))(*(arg.encode() for arg in arguments))
    mono.mono_main.argtypes = (ctypes.c_int, ctypes.POINTER(ctypes.c_char_p))
    mono.mono_main.restype = ctypes.c_int
    sys.exit(mono.mono_main(len(arguments), argv))
'@
& $python -c $runner $runtime @args
exit $LASTEXITCODE
