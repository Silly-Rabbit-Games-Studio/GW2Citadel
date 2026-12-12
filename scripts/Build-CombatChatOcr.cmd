@echo off
setlocal
set "nativeRoot=%~dp0.."
set "buildDir=%nativeRoot%\artifacts\native"
set "vsWhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%vsWhere%" goto :noCompiler
for /f "usebackq tokens=*" %%V in (`"%vsWhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vsDir=%%V"
if not defined vsDir goto :noCompiler
call "%vsDir%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
if not exist "%buildDir%\" mkdir "%buildDir%"
pushd "%buildDir%" || exit /b 1
cl /nologo /EHsc /std:c++20 /O2 /MT /LD /I"%WindowsSdkDir%Include\%WindowsSDKVersion%cppwinrt" "%nativeRoot%\src\GW2Citadel.Ocr\CombatChatOcr.cpp" /link /OUT:GW2Citadel.Ocr.dll windowsapp.lib oleaut32.lib
set "buildResult=%errorlevel%"
popd
exit /b %buildResult%
:noCompiler
echo Building the chat reader requires Visual Studio C++ Build Tools and the Windows 10 or 11 SDK.
exit /b 1
