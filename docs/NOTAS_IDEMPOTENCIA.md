# Idempotencia en ventas y devoluciones (ticket 2-23)

Evita duplicar una venta o una devolución cuando la respuesta del backend se pierde (timeout, corte de red, 5xx).
El backend ya implementa la idempotencia (tabla `operaciones_idempotencia`); la app solo envía la clave y recupera el resultado.

## Componentes

| Archivo | Papel |
|---|---|
| `Services/Idempotencia/EjecutorIdempotente.cs` | Núcleo. Singleton registrado en `MauiProgram.cs`. |
| `Models/Responses/OperacionIdempotenteApi.cs` | DTO de la consulta de operación. |
| `Api/IApiClient.cs` / `ApiClient.cs` | `PostAsync(path, body, headers, ct)`: permite añadir cabeceras. |
| `Services/MobileVentasService.cs` | `CrearVentaAsync`, `CrearVentaTecAsync`, `DevolverAsync` pasan por el ejecutor. |
| ViewModels de Carrito, Datos cliente TEC y Nueva devolución | Muestran el progreso y capturan `ResultadoDesconocidoException`. |

Operaciones cubiertas: `ventas.crear` (`api/mobile/ventas/crear`, incluida venta TEC) y `ventas.devolver` (`api/mobile/ventas/devolver`).
Los payloads y los cálculos no cambian.

## Contrato con el backend

- Cabecera `Idempotency-Key: <UUID>` en el POST.
- Mismo payload y misma clave: el backend devuelve la respuesta original (cabecera `Idempotent-Replayed`), sin recrear.
- Misma clave con payload distinto: 422.
- Misma clave aún en proceso: 409 «procesando».
- `GET api/mobile/ventas/operacion/{clave}`: estado `en_proceso`, `completada` o `fallida`, más la `respuesta` original.
  Un 404 con «esa clave» significa que la operación nunca llegó.
- El principal es el billetero, así que las claves quedan aisladas por expendio.

## Reglas en la app

1. **Una clave por intención.** La identidad es operación más payload; la clave es un UUID.
   Se guarda en memoria mientras el resultado sea desconocido y no se genera otra por reintento.
2. **Se descarta la clave** solo con éxito o con un rechazo definitivo: 4xx, salvo 408 y 409 «procesando».
3. **Resultado desconocido:** timeout (`TaskCanceledException` sin cancelación del usuario),
   `HttpRequestException`, `IOException`, `TimeoutException`, 5xx, 2xx ilegible o 409 «procesando».
   Entonces se consulta la operación:
   - `completada`: se recupera la respuesta original, sin recrear.
   - `en_proceso`: se vuelve a consultar cada 3 s, hasta 60 s.
   - 404 «esa clave»: se reenvía **una sola vez** con la misma clave.
   - Sigue desconocido al agotar la espera: se lanza `ResultadoDesconocidoException`, la clave se conserva y el siguiente intento del usuario la reutiliza.
4. **Sin doble disparo.** Una llamada con la misma identidad mientras otra está en vuelo se une a la misma ejecución; no envía otro POST.
5. **Mensajes** vía `IProgress<string>`: «Procesando…», «Confirmando el resultado de la operación…», «Reenviando la operación (misma clave)…».

## Limitaciones

- La clave vive en memoria. Si la app se cierra con un resultado desconocido, se pierde.
  El backend sigue evitando duplicados por sus reglas naturales (billete ya vendido: 409; devolución duplicada: 409),
  pero el usuario verá ese 409 y no el resultado original.
- La espera de 60 s y el intervalo de 3 s son constantes de `EjecutorIdempotente`.
- `HttpClient.Timeout` global (30 s) no se modificó.

## Pruebas

- `tests/MiCachito.Mobile.Tests/EjecutorIdempotenteTests.cs`: unitarias (clave estable, recuperación, 409/422, red, concurrencia).
- `tests/MiCachito.Mobile.Tests/E2EIdempotenciaMobileTests.cs`: integración contra el backend de desarrollo.
  Solo corre si existen `MICACHITO_E2E_BASE`, `MICACHITO_E2E_TOKEN` y `MICACHITO_E2E_IDS`.
  Hay que usar un expendio y billetes de PRUEBA temporales, nunca datos reales, y limpiarlos al terminar.
- Ejecutar: `dotnet test` en `tests/MiCachito.Mobile.Tests`.
