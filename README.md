# Stream Quest

Muestra en Windows la vista de un Meta Quest 3 conectado por USB. Quest Web Cast usa la captura de pantalla del visor y un puente ADB hacia `127.0.0.1:27184`. El flujo de video es local y se probó con el Wi‑Fi del Quest apagado.

## Instalar y usar

1. Descarga el MSI x64 desde [GitHub Releases](../../releases/latest) y ejecútalo en Windows 10 22H2 o Windows 11 x64. Incluye ADB, la app del Quest, scrcpy y el runtime de .NET. Si Windows necesita el controlador USB, instálalo desde Meta. [Oculus ADB Drivers](https://developers.meta.com/vr/downloads/package/oculus-adb-drivers/)
2. Habilita el modo desarrollador desde Meta Horizon en el celular. Conecta las gafas con un cable USB de datos y acepta la autorización ADB dentro del visor. [Configuración del dispositivo](https://developers.meta.com/vr/documentation/native/android/mobile-device-setup/)
3. Abre **Quest Web Cast** desde Inicio y pulsa **Mostrar por USB**. El lanzador instala o actualiza la app en las gafas si hace falta.
4. Dentro del Quest, pulsa **Iniciar vista web por USB** y confirma compartir la pantalla completa.

**Stream Quest - Visor directo** abre el visor de scrcpy. **Activar inicio automático** inicia el conector al entrar a Windows.

## Qué se probó en la versión 1.0.5

En Windows 11 con un Quest 3 y el Wi‑Fi del visor apagado, el panel recibió 608 fotogramas distintos en 720p durante 40 segundos sin errores. Después de retirar el puerto reenviado de forma controlada, el conector lo restableció en 2,8 segundos y volvió a mostrar imágenes. La conexión de Windows permaneció activa. El canal de audio entregó muestras PCM en silencio durante la prueba y queda pendiente confirmar sonido desde una aplicación del Quest.

## Compilar en Windows

Necesitas Java 17, Gradle 8.4, Android SDK Platform 35, el SDK de .NET 10, PowerShell 7 y WiX CLI 6. Usa `ANDROID_HOME` para indicar la ubicación del SDK Android.

```powershell
gradle -p quest-web-cast :app:assembleDebug
dotnet tool install --global wix --version 6.0.2
./installer/Build-Installer.ps1 -Wix wix -WorkDirectory .tmp/installer -OutputDirectory bin/installer -Version 1.0.5
```

El empaquetado descarga scrcpy 3.3.4 desde su publicación oficial cuando falta y comprueba el SHA-256 del ZIP. Un APK reconstruido en otro equipo requiere la misma firma Android para actualizar una instalación previa. La clave de firma se conserva fuera del repositorio.

La app de captura Android está en `quest-web-cast/`, el conector ADB en `scripts/` y el empaquetado y los avisos de terceros en `installer/`. La interfaz de Windows se compila desde `StreamQuest.csproj`.
