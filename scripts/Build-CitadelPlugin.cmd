@echo off
rem Builds the Citadel arcDPS plugin (arcdps_gw2citadel.dll) that ships inside the app download.
setlocal
set "nativeRoot=%~dp0.."
set "buildDir=%nativeRoot%\artifacts\native"
set "pluginSrc=%nativeRoot%\src\GW2Citadel.ArcExtension"
set "vsWhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%vsWhere%" goto :noCompiler
for /f "usebackq tokens=*" %%V in (`"%vsWhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vsDir=%%V"
if not defined vsDir goto :noCompiler
call "%vsDir%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
if not exist "%buildDir%\" mkdir "%buildDir%"
if not exist "%buildDir%\plugin-obj\" mkdir "%buildDir%\plugin-obj"
pushd "%buildDir%" || exit /b 1
cl /nologo /EHsc /std:c++20 /O2 /MT /LD /Brepro /I"%pluginSrc%\include" /Fo"plugin-obj\\" "%pluginSrc%\src\extension.cpp" "%pluginSrc%\src\event_converter.cpp" "%pluginSrc%\src\pipe_server.cpp" /link /Brepro /OUT:arcdps_gw2citadel.dll advapi32.lib bcrypt.lib
set "buildResult=%errorlevel%"
popd
exit /b %buildResult%
:noCompiler
echo Building the Citadel plugin requires Visual Studio C++ Build Tools.
exit /b 1
