"""Builds the release files into dist/. Run build.sh first.

usage: python package.py <BepInEx_win_x86_5.4.23.6.zip> <prism.dll>
"""
import hashlib, os, subprocess, sys, zipfile

VERSION = "1.0.2"
BEPINEX_SHA256 = "a4024dafaca5d3784097e34b3c2921415030c0b461e52f30053ed8914be9622d"
CSC = "C:/Program Files/dotnet/sdk/8.0.428/Roslyn/bincore/csc.dll"
FW = "C:/Windows/Microsoft.NET/Framework/v4.0.30319/"
PLUGIN = "BepInEx/plugins/LetterQuestAccess/"

bepinex, prism = map(os.path.abspath, sys.argv[1:3])
os.chdir(os.path.dirname(os.path.abspath(__file__)))
os.makedirs("dist", exist_ok=True)
with open(bepinex, "rb") as f:
    if hashlib.sha256(f.read()).hexdigest() != BEPINEX_SHA256:
        sys.exit("This is not the official BepInEx_win_x86_5.4.23.6.zip")

release = "dist/LetterQuestAccess-%s.zip" % VERSION
with zipfile.ZipFile(bepinex) as src, zipfile.ZipFile(release, "w", zipfile.ZIP_DEFLATED) as out:
    for i in src.infolist():
        if not i.is_dir() and i.filename != "changelog.txt":
            out.writestr(i.filename, src.read(i))
    out.write("packaging/Accessibility readme.txt", "Accessibility readme.txt")
    out.write("packaging/BepInEx.cfg", "BepInEx/config/BepInEx.cfg")
    out.write("build/LetterQuestAccess.dll", PLUGIN + "LetterQuestAccess.dll")
    out.write("build/PrismSpeaker.exe", PLUGIN + "PrismSpeaker.exe")
    out.write(prism, PLUGIN + "prism.dll")
    out.write("LICENSE", PLUGIN + "licenses/LetterQuestAccess/LICENSE.txt")
    for d, _, files in os.walk("packaging/licenses"):
        for n in files:
            p = os.path.join(d, n)
            out.write(p, PLUGIN + "licenses/" + os.path.relpath(p, "packaging/licenses").replace("\\", "/"))

refs = ["mscorlib", "System", "System.Core", "System.Drawing", "System.Windows.Forms", "System.IO.Compression"]
subprocess.check_call(["dotnet", "exec", CSC, "-nologo", "-noconfig", "-nostdlib", "-target:winexe", "-optimize", "-langversion:5",
    "-win32manifest:installer/app.manifest", "-resource:%s,payload.zip" % release, "-out:dist/LetterQuestAccess-%s-Setup.exe" % VERSION]
    + ["-r:%s%s.dll" % (FW, r) for r in refs] + ["installer/Setup.cs"])
for n in sorted(os.listdir("dist")):
    with open("dist/" + n, "rb") as f:
        print(hashlib.sha256(f.read()).hexdigest(), n)
