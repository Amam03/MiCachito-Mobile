# Instrucciones para OpenCode: servidor configurable en MiCachito.Mobile

Referencia práctica para mantener la **dirección del servidor configurable desde el Login** al generar nuevas APK o instalaciones.
Léelo completo antes de tocar `AppSettings`, `MauiProgram`, `LoginViewModel`, `LoginPage` o la compilación de la APK.

## 1. Para qué existe

Mobile se demuestra contra instalaciones locales de MiCachito (Laragon: Apache en el puerto 80, API en `/micachito-api/web/`) y la
dirección cambia entre sitios. Antes la URL se fijaba **al compilar** (`ApiBaseUrl` → `API_BASE_URL`) y el `HttpClient` tenía una
`BaseAddress` inmutable, así que cambiar de servidor exigía un APK nuevo. Ahora la URL se cambia **en la app, sin recompilar**.

## 2. Qué se implementó y en qué archivos

| Archivo | Función |
|---|---|
| `Helpers/AppSettings.cs` | `UrlPredeterminada` (`API_BASE_URL` de compilación o `http://10.0.2.2:8080/`), `UrlGuardada` (Preferences, clave `servidor_url_api`, se revalida al leer), `BaseUrl` (propiedad: guardada ?? predeterminada, evaluada en cada uso), `GuardarUrl`, `RestablecerUrl`. |
| `Helpers/ServidorUrl.cs` | Validación/normalización pura: http/https, host, sin `usuario:clave@`/`?`/`#`, `/` final. **http:// solo para destinos locales/privados**; públicos exigen https:// (`EsHostLocal`, `MensajeHttpsPublico`). `SonIguales` compara direcciones. |
| `Helpers/DesbloqueoPorToques.cs` | Gesto para habilitar el panel: 7 toques seguidos (≤ 2 s entre toques) en el logo. Reloj inyectado → testeable. |
| `Api/ServidorActualHandler.cs` | `DelegatingHandler`: reescribe cada petición del host marcador `servidor.micachito.invalid` a `AppSettings.BaseUrl`. |
| `Services/ServidorConexionProbe.cs` | Botón **Probar**: GET anónimo a `api/mobile/auth/verify` (sin Authorization, no escribe). |
| `Services/CambioServidor.cs` | Coordina el cambio: si el servidor cambia limpia **sesión + carrito TEC** *antes* de guardar; con la misma dirección no borra nada; si la limpieza falla, no cambia la dirección. |
| `MauiProgram.cs` | `BaseAddress = ServidorActualHandler.BaseMarcador` + `.AddHttpMessageHandler(() => new ServidorActualHandler(() => AppSettings.BaseUrl))`. |
| `ViewModels/LoginViewModel.cs` | `ToqueLogo`, `AlternarServidor`, `ProbarServidor`, `GuardarServidor`, `RestablecerServidor`; recibe `CarritoTecService` (DI) para el vaciado. |
| `Views/LoginPage.xaml` | Gesto en el logo, etiqueta "Servidor: … ⚙" (visible solo si `ServidorHabilitado`), panel (Entry + Probar/Guardar/Restablecer) y `ScrollView`. |
| `tests/MiCachito.Mobile.Tests/` | `ServidorConfigurableTests.cs` (URL base, handler, probe) y `ServidorSeguridadTests.cs` (protocolo HTTP/HTTPS, desbloqueo, cambio de servidor); los 5 archivos puros están enlazados en `MiCachito.Mobile.Tests.csproj`. |

## 3. Cómo funciona desde el Login

1. **Panel oculto** por defecto (cualquier usuario ve el Login normal). Para abrirlo: **7 toques seguidos en el logo**. Vuelve a ocultarse al
   recrear la pantalla de Login. *Es discreción, no autenticación*; la protección real son las reglas de protocolo.
2. Escribir la dirección → **Probar** (anónimo, solo lectura) → **Guardar**. **Restablecer** vuelve a la predeterminada del APK.
3. Reglas (`ServidorUrl.TryNormalizar`):
   - Sin esquema: se asume `http://` si el destino es local/privado y `https://` si es público.
   - `http://` permitido solo para: `localhost`, `127.0.0.0/8`, `10/8`, `172.16/12`, `192.168/16`, `169.254/16`, `::1`, `fc00::/7`, `fe80::/10`,
     nombres de una sola etiqueta (nombre de equipo) y sufijos `.local .lan .test .internal .localdomain .home.arpa .localhost`.
   - Cualquier otro destino con `http://` se rechaza con `ServidorUrl.MensajeHttpsPublico`.
   - Se rechazan `ftp://` y otros esquemas, credenciales incrustadas, `?query`, `#fragmento` y hosts inválidos.
   - La URL guardada termina siempre en `/` (las rutas de `ApiEndpoints` son relativas sin `/` inicial).
4. **Cambio de servidor** (`CambioServidor`): si la dirección normalizada difiere de la vigente (sin distinguir mayúsculas ni `/` final) se ejecuta
   `ISessionService.ClearAsync()` + `CarritoTecService.VaciarAsync()` (los mismos borrados del cierre de sesión) y **luego** se guarda.
   **No se llama a logout remoto** (el servidor anterior puede no estar disponible y su token no sirve en el nuevo). Misma dirección = no se borra nada.
   Si la limpieza lanza excepción, no se cambia el servidor y se avisa al usuario.
5. El `HttpClient` conserva `BaseAddress = http://servidor.micachito.invalid/`; `ServidorActualHandler` la sustituye por `AppSettings.BaseUrl` en **cada
   petición**, por lo que también aplica a servicios singleton ya creados y no requiere reiniciar la app.

## 4. Conexión por USB (ADB reverse)

```
Celular: app → http://127.0.0.1:8080/micachito-api/web/
   └─ USB: adb reverse tcp:8080 tcp:80 → Laptop: Apache :80 → Yii2 → MySQL local
```
- `adb devices` → debe verse `<serie>  device` (si dice `unauthorized`, aceptar la huella RSA en el celular).
- `adb reverse tcp:8080 tcp:80` → el puerto 8080 **del celular** se reenvía al puerto 80 **de la laptop** (si Apache usa otro puerto, cambiar el segundo número).
- `adb reverse --list` / `adb reverse --remove-all` / `adb kill-server` → listar, quitar túneles y detener ADB.
- Verificar en Chrome del celular: `http://127.0.0.1:8080/micachito-api/web/api/mobile/auth/verify` → JSON de "no autorizado" (correcto).
- Los scripts y ADB portable están **fuera del repositorio**, en `C:\Users\amati\Documents\MiCachito_Demo_Mobile` (`conectar.bat`, `desconectar.bat`, `LEEME.txt`).
- `http://127.0.0.1:...` está permitido por las reglas (loopback). Hotspot: `http://<IP de la laptop>/micachito-api/web/` (IP privada, también permitido).

## 5. Qué revisar ANTES de generar una nueva APK

1. `git status`, `git branch --show-current` (debe ser `master`), `git log -1 --oneline`. No cambiar de rama.
2. Confirmar que existen y siguen sin eliminar: `Helpers/ServidorUrl.cs`, `Helpers/DesbloqueoPorToques.cs`, `Api/ServidorActualHandler.cs`,
   `Services/ServidorConexionProbe.cs`, `Services/CambioServidor.cs`.
3. `Select-String -Path MauiProgram.cs -Pattern 'ServidorActualHandler'` → **2** coincidencias (BaseAddress y AddHttpMessageHandler).
4. `Select-String -Path Helpers\AppSettings.cs -Pattern 'UrlGuardada'` → presente; `BaseUrl` debe seguir siendo **propiedad** (no `static readonly`).
5. `dotnet test` en verde (sección 7).
6. Si cambiaron recursos/imágenes o aparece el crash `No view found for id ... (id/left)`: borrar `obj\Debug\net10.0-android` y `bin\Debug\net10.0-android` antes de compilar.

## 6. Cómo compilar la APK sin perder estas modificaciones

```powershell
cd C:\Users\amati\Documents\MiCachito.Mobile
dotnet build MiCachito.Mobile.csproj -f net10.0-android -c Debug "-p:ApiBaseUrl=http://127.0.0.1:8080/micachito-api/web/"
```
- La propiedad `ApiBaseUrl` de línea de comandos define la **URL predeterminada** del APK (tiene prioridad sobre `MiCachito.Mobile.csproj.user`, que es local e ignorado por git).
  La salida debe mostrar `MiCachito: API_BASE_URL=http://127.0.0.1:8080/micachito-api/web/ (definida por la propiedad ApiBaseUrl)`.
- **No** escribir la URL en el código ni usar IPs LAN fijas. Para otra instalación basta cambiar la dirección desde el panel Servidor (sin recompilar) o pasar otro `ApiBaseUrl`.
- APK resultante: `bin\Debug\net10.0-android\com.companyname.micachito.mobile-Signed.apk` (~115 MB, Debug autónomo con `EmbedAssembliesIntoApk=true`, firmado con la llave de depuración del equipo).
  Una compilación limpia tarda ~3 min. Release no está probado.
- Copiarla a `C:\Users\amati\Documents\MiCachito_Demo_Mobile\MiCachito.apk` y actualizar `verificacion\MiCachito.apk.sha256` y `VERSION.txt`.
- Verificar que la APK conserva los cambios (lectura del zip, sin instalar): `lib/arm64-v8a/lib_MiCachito.Mobile.dll.so` debe contener (UTF-16, probar ambos alineamientos de byte)
  `servidor.micachito.invalid`, `deben usar https://` y `No se pudieron limpiar los datos locales`; `lib/arm64-v8a/libxamarin-app.so` debe contener (ASCII)
  `API_BASE_URL` y `http://127.0.0.1:8080/micachito-api/web/`.

## 7. Pruebas que debes ejecutar

```powershell
cd C:\Users\amati\Documents\MiCachito.Mobile\tests\MiCachito.Mobile.Tests
dotnet test    # esperado: 249 correctas, 0 fallos (200 previas a esta corrección + 49 nuevas de seguridad)
```
Cobertura de lo implementado: normalización y rechazos de URL; HTTP solo local/privado y HTTPS para públicos (incluida la URL de la demo USB);
gesto de 7 toques y reinicio por pausa; handler (reescritura, cambio de servidor en el mismo `HttpClient`); probe (401/200 JSON, 404, HTML, 500, sin conexión);
`CambioServidor` (limpia antes de guardar, no limpia con la misma dirección, no guarda si la limpieza falla, restablecer).
No cubierto por pruebas automáticas: `AppSettings` (Preferences), el `LoginViewModel` y el registro del handler en `MauiProgram`; se validan en el dispositivo.

## 8. Qué NO debes eliminar ni modificar

- No elimines la configuración dinámica ni vuelvas a una URL fija (`static readonly string BaseUrl`, `new Uri(AppSettings.BaseUrl)` en el `HttpClient`).
- No quites el gesto de desbloqueo para dejar el panel siempre visible, ni relajes las reglas de `ServidorUrl` (HTTPS para públicos).
- No cambies "Probar" para que use credenciales, `login` ni endpoints que escriban.
- No envíes logout remoto al cambiar de servidor ni borres datos cuando la dirección es la misma.
- No cambies contratos de API ni rutas de `ApiEndpoints` (relativas, sin `/` inicial). No toques TAECEL ni identificadores de producto.
- **Backend** (`C:\Users\amati\Documents\MiCachito\back`), **Desktop** (`...\front`), el paquete de instalación (`C:\temp\MiCachito_Instalación 13`) y las bases de datos: **no modificar**.
- Respeta las reglas del proyecto: rama `master` en Mobile, **sin commit/push/merge** salvo autorización expresa; nunca `git add .`; no versionar `.csproj.user`, `bin/`, `obj/`, APK ni `MiCachito_Demo_Mobile`.

## 9. Limitaciones conocidas

- El gesto de 7 toques es discreción, no autenticación; con el teléfono desbloqueado alguien que lo conozca podría abrir el panel (solo podría apuntar a destinos locales/privados o HTTPS).
- Se valida solo la forma de la dirección; un servidor HTTPS público arbitrario sigue siendo permitido por diseño.
- Solo se probó Debug. En Release (recorte/AOT) no se ha probado.
- `android:allowBackup="true"` (preexistente): la URL guardada puede entrar en copias automáticas de Android.
- No se verificó qué hace .NET con `Authorization` ante redirecciones 3xx hacia otro host.
- Los datos de la laptop de Lotería (Apache en el puerto 80, `Host: 127.0.0.1:8080` atendido por el vhost por defecto) provienen del usuario y no se han verificado en esa laptop.
- Documentación extendida y guía para un segundo teléfono: `C:\Users\amati\Documents\MiCachito_Demo_Mobile\documentacion\`.
