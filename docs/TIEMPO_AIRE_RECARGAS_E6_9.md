# E6.9 — Tiempo Aire de Mobile conectado a TAECEL (recargas reales del backend)

Estado: **implementado y validado por simulación y por contrato** (pruebas unitarias con el `ApiClient` real y JSON generado con el
código real del backend). **Pendiente de validación real desde la app** (emulador/dispositivo + una recarga real autorizada).
Este documento reemplaza a `TIEMPO_AIRE_INTEGRACION.md` (agosto 2026, "no existe integración real"), que queda como historia.
Backend: `docs/TAECEL_E6_6_API_Y_WORKER.md`, `TAECEL_E6_7_…` y `TAECEL_E6_8_VALIDACION_REAL.md` del repositorio del backend (rama `dev`).

## 1. Arquitectura (View → ViewModel → Service → IApiClient → Backend)

| Capa | Pieza | Responsabilidad |
|---|---|---|
| Service (puro, sin MAUI) | `Services/TiempoAireService.cs` | Catálogo, solicitud con `referencia_idempotencia`, seguimiento cada 4 s, recuperación, historial. **Singleton** (las referencias pendientes sobreviven entre pantallas) |
| Service (puro) | `Services/TiempoAireTelefono.cs` | Validación local del teléfono (ayuda; el backend es la autoridad) |
| Modelos | `Models/Responses/TiempoAireApi.cs` | `ProveedorTiempoAireApi`, `SolicitudRecargaApi`, `RecargaApi`, `HistorialRecargasApi` (campos exactos del backend, snake_case) |
| Endpoints | `Api/ApiEndpoints.cs` → `MobileTiempoAire` | Rutas del backend |
| ViewModels | `TiempoAireViewModel`, `MontosTiempoAireViewModel`, `NumeroTelefonoTiempoAireViewModel` | Estado de pantalla y comandos; sin HTTP directo |
| Views | `TiempoAirePage`, `MontosTiempoAirePage`, `NumeroTelefonoTiempoAirePage` (+ panel de resultado) | Mismo diseño y navegación; añaden indicador de carga, errores con «Reintentar» y el panel de la recarga |
| Apariencia | `Data/TiempoAireData.cs` | **Solo** colores y logos por `id_app`; `DesdeBackend()` combina el catálogo del backend con la apariencia local. Ya no se usa para vender |

Autenticación y permisos: se usa el `IApiClient` existente (token de la sesión). La app **nunca envía el billetero**: sale de la sesión; el permiso
`tiene_tiempo_aire` lo valida el backend (403 con su mensaje).

## 2. Flujo

1. **Proveedores** (`GET api/mobile/tiempo-aire/proveedores`): se cargan al aparecer la pantalla; si falla se muestra el error con «Reintentar» (no se inventa un catálogo).
   `id_app` enlaza con la apariencia local. **Solo se ofrecen los montos que el backend marca como vendibles** (`montos_vendibles`, ver §2.1); se descartan además montos ≤ 0 y los proveedores que se quedan sin ningún monto.
2. **Montos**: los vendibles del proveedor elegido (los mismos que se calcularon al cargar el catálogo).
3. **Teléfono**: dos campos que deben coincidir + validación (10 dígitos, no empieza con 0, no repetido). **Finalizar** queda deshabilitado con una recarga en curso o con el panel abierto.
4. **Finalizar** → `POST api/mobile/tiempo-aire/recargas` `{codigo_proveedor, monto, telefono, referencia_idempotencia}`:
   - **Una referencia (UUID) por intención** (billetero + proveedor + monto + teléfono). Se **reutiliza** en cada reintento mientras la operación no sea final o su resultado sea desconocido; se descarta al llegar a un estado final (o a los 15 min si quedó sin resolver).
   - **Doble toque / navegación**: dos llamadas idénticas simultáneas comparten una sola ejecución; el botón se bloquea; no se puede retroceder mientras se procesa.
   - 4xx del backend (422 no vendible, 409 ya hay una recarga en proceso, 403 sin permiso, 400…) = rechazo definitivo: se muestra su mensaje y se descarta la referencia.
   - Sin conexión, timeout, 5xx, 408, 429 = **resultado desconocido**: se conserva la referencia y se ofrece «Reintentar» (misma referencia → el backend devuelve la operación existente; no se duplica).
5. **Seguimiento**: `GET api/mobile/tiempo-aire/recargas/{id}` cada 4 s (rango pedido 3–5 s) mientras el estado sea `reservada|enviando|solicitada|pendiente`, hasta 120 s. Una consulta perdida no cambia nada y se reintenta. Al agotarse la espera la operación queda «en proceso» con «Consultar de nuevo» (la referencia se conserva).
6. **Estados** (los informa el backend; la app no inventa ninguno):

| Estado del backend | La app muestra |
|---|---|
| `exitosa`, `conciliada_exitosa` | **Recarga exitosa** (con folio) — solo aquí se muestra éxito |
| `fallida`, `conciliada_fallida`, `rechazada`, `no_enviada` | No se pudo completar la recarga |
| `reembolsada` | Recarga reembolsada |
| `incierta` | Verificando tu recarga + **«Verificar mi recarga»** (solo en este estado) y «Consultar de nuevo» |
| `reservada`, `enviando`, `solicitada`, `pendiente` | Procesando… (indicador) |
| estado final desconocido | Mensaje del backend sin afirmar éxito ni fallo |

7. **Recuperar** (`POST …/recargas/{id}/recuperar`): solo con `incierta`; no reenvía nada a TAECEL ni crea otra recarga; después se sigue consultando (incluso en `incierta`) hasta un resultado.
8. Si la primera respuesta ya es una operación **final anterior** con la misma referencia (`creacion: existente`), se indica que *no se creó una recarga nueva*.
9. Historial (`GET …/recargas`): disponible en `TiempoAireService.ListarAsync` (limite, antes_id, estado); **no se agregó pantalla** (fuera del alcance de las pantallas existentes).

### 2.1 Montos disponibles (criterio y origen)
- **Fuente de la verdad:** una equivalencia producto local ↔ producto TAECEL **aprobada y vigente** (`taecel_equivalencias`; producto disponible, elegible, sin conflicto, mismos código, monto y hashes). Es el criterio con el que el backend crea una recarga (`TaecelEquivalenciaService::resolver`); si no se cumple responde 422 «no está disponible».
- **Backend (cambio aditivo, solo Tiempo Aire):** `GET proveedores` conserva `montos` (catálogo local completo: contrato existente que también usa Escritorio) y agrega por proveedor `montos_vendibles` (subconjunto con equivalencia aprobada y vigente, calculado con `TaecelEquivalenciaService::vendibles()` en solo lectura). Si el servicio de recargas no puede operar (producción bloqueada o sin configurar) devuelve `[]`; si no pudo determinarse, omite el campo.
- **Mobile:** muestra `montos ∩ montos_vendibles`; si el campo no viene (backend anterior) conserva el catálogo positivo y es la solicitud la que valida. No hay listas ni equivalencias en la app.
- **Evidencia real (BD de pruebas):** 34 proveedores, 286 montos locales, **176 vendibles**; 11 proveedores no tienen ningún monto vendible (Telcel X TIEMPO, Soriana Movil, Soriana Movil Paquetes, DIRY Móvil, PILLO FON, Cierto, netwey, VALOR TELECOM, VALOR TELECOM PAQUETES, Wimo telecom, Chip Macropay) y dejan de ofrecerse: **23 proveedores / 176 montos** en pantalla. Movistar pasa de 16 montos locales a 12: 10, 20, 30, 50, 60, 80, 100, 120, 150, 200, 300, 500 (el 0.00 y los demás no aprobados quedan fuera).

## 3. Pruebas ejecutadas (simuladas; sin red ni recargas reales)

`dotnet test tests/MiCachito.Mobile.Tests` → **159 pruebas, 159 correctas, 0 fallidas, 0 omitidas** (sin duplicados ni pruebas sin descubrir; verificado con el archivo `.trx`). Desglose real:

| Clase | Pruebas |
|---|---|
| BilleteParserTests | 28 |
| DepositoTipoTests | 10 |
| E2EIdempotenciaMobileTests | 3 |
| EjecutorIdempotenteTests | 27 |
| EstadoCuentaServiceTests | 5 |
| FacturacionComisionTextoTests | 5 |
| PresentacionDevolucionTests | 9 |
| **TiempoAireServiceTests** (E6.9) | **61** |
| **TiempoAireContratoBackendTests** (E6.9) | **11** |
| **Total** | **159** (87 preexistentes + 72 de E6.9) |

> Corrección: el informe anterior decía «147 previas + 9 = 156». Era un error de lectura: 147 era el total tras agregar las 60 pruebas del servicio (87 preexistentes + 60); con las 9 de contrato daban 156. Con el filtro de montos vendibles se agregaron 1 prueba de servicio y 1 de contrato (la de catálogo real se reescribió y se agregó la del backend anterior).

- `TiempoAireServiceTests` (catálogo y filtro de vendibles, teléfono, mapeo de los 12 estados, cuerpo exacto del POST, seguimiento y progreso, éxito solo con confirmación, finales no exitosos, datos incompletos, idempotencia por fallo de red/timeout/5xx/408, rechazos 4xx, doble toque simultáneo, intenciones distintas, no compartir referencias entre billeteros, caducidad, operación anterior final, consultas perdidas, espera agotada, incierta y recuperación, historial, contrato JSON).
- `TiempoAireContratoBackendTests`: el `ApiClient` real + JSON **generado por el código real del backend** (operaciones de pruebas 7951/7844 y el catálogo real con `montos_vendibles`): sobre `{success,data,message}`, nombres de campos, la cuenta 34/286/176, los montos de Movistar, backend anterior sin el campo, errores 404/422/409/403/503.
- Compilación de la app: `dotnet build MiCachito.Mobile.csproj -f net10.0-android` → **0 errores** (incluida la generación de XAML; repetida tras el filtro de vendibles); sin advertencias nuevas en los archivos modificados.

## 4. Hallazgos (backend sin modificar)
1. ~~`GET proveedores` devolvía el catálogo local (286 montos) sin distinguir lo vendible (176)~~ **Resuelto** con el campo aditivo `montos_vendibles` (§2.1).
2. El catálogo real trae un monto **0.00** en Movistar (dato); la app lo descarta.
3. `ApiClient` devuelve solo `data` (el `message` del sobre no está disponible); los mensajes de estado ya vienen en `data.mensaje`.

## 5. Pendientes para la validación real desde Mobile
- Ejecutar la app (emulador Android con `http://10.0.2.2:8080/` o dispositivo) con el backend levantado (`.env` TAECEL, `php.ini` con `curl.cainfo`) **y el worker en ejecución** (`php yii taecel-worker/procesar --ejecutar=1`): el seguimiento con `StatusTXN` depende de él (ventana de 60 s).
- Pruebas de interfaz manuales: catálogo, montos, validación de teléfono, panel de procesamiento, bloqueo de doble toque, regreso a la lista, error de red con «Reintentar».
- **Una** recarga real de $10 con autorización expresa (el backend ya conserva la operación 7951 como referencia de prueba).
- Los ViewModels (MAUI) no tienen pruebas unitarias en este repositorio (el proyecto de pruebas solo compila lógica pura): su lógica de decisión vive en `TiempoAireService`, que sí está probado.

## 6. Prueba en teléfono (2026-12-02) y mensaje del rechazo por duplicado
- Operaciones: 8270 y 8272 exitosas (la 8270 quedó en «Procesando» porque el worker no estaba corriendo; se cerró al arrancarlo), 8271 rechazada por TAECEL (error 3128: el mismo número no admite otra recarga en menos de 10 minutos; sin cargo).
- La app mostraba el mensaje genérico «No se pudo completar la recarga» y parecía una falla técnica. Ahora el backend entrega, **solo en ese rechazo**, «Este numero ya recibio una recarga hace menos de 10 minutos. Espera unos minutos para intentarlo de nuevo. No se hizo ningun cargo.» La app lo muestra tal cual (`data.mensaje`); no requiere cambios de código en Mobile ni nueva compilación.
- Prueba: `Solicitud_ElRechazoPorDuplicadoMuestraTalCualElMotivoDelBackend…` con el JSON real de la operación 8271 (ahora 159 pruebas en total).
