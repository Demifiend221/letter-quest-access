#!/bin/bash
# usage: build.sh <game dir> <BepInEx core dir>
cd "$(dirname "$0")"; M="$1/letterquestremastered_Data/Managed"; mkdir -p build
dotnet exec "C:/Program Files/dotnet/sdk/8.0.428/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -target:library -optimize -langversion:9 -nowarn:0618,0436,0649,1701,1702 -out:build/LetterQuestAccess.dll \
 -r:"$M/mscorlib.dll" -r:"$M/System.dll" -r:"$M/System.Core.dll" -r:"$M/UnityEngine.dll" -r:"$M/Assembly-CSharp.dll" -r:"$M/Assembly-CSharp-firstpass.dll" -r:"$2/BepInEx.dll" -r:"$2/0Harmony.dll" "${@:3}" plugin/*.cs
# 64-bit speech helper. prism.dll (Prism 0.18.4, dynamic release build) must sit beside it.
F="C:/Windows/Microsoft.NET/Framework64/v4.0.30319"
dotnet exec "C:/Program Files/dotnet/sdk/8.0.428/Roslyn/bincore/csc.dll" -nologo -noconfig -nostdlib -platform:x64 -target:exe -optimize -out:build/PrismSpeaker.exe -r:"$F/mscorlib.dll" -r:"$F/System.dll" -r:"$F/System.Core.dll" helper/PrismSpeaker.cs
