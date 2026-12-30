using UICascaron.Core.Sync;
using System.Reflection;
using UICascaron.Core.Auth;

namespace UICascaron.Shell;

/// <summary>
/// La configuración del cascarón, fijada al compilar (propiedades -p:FcCanal, -p:FcCanalUrl, -p:FcReceptorUrl,
/// -p:FcKeyId, -p:FcIngreso, -p:FcDesbloqueo, -p:FcApiUrl, -p:FcOidcAutoridad, -p:FcOidcClienteId, -p:FcPantallasDeSesion y -p:FcEsquemaDeAlta del .csproj,
/// que valida las combinaciones en IngresoDelCascaron.targets). Así la misma fuente apunta a un túnel de prueba o a un
/// servidor propio sin editar código.
/// </summary>
public sealed class ConfiguracionDelCascaron
{
    public ConfiguracionDelCascaron()
    {
        Canal = Leer("FcCanal", "dev");
        CanalUrl = new Uri(Leer("FcCanalUrl", "https://canal.invalid").TrimEnd('/') + "/");
        ReceptorUrl = new Uri(Leer("FcReceptorUrl", CanalUrl.ToString()).TrimEnd('/') + "/");
        KeyId = Leer("FcKeyId", "demo-2026");
        DiasDeLoEnviado = int.TryParse(Leer("FcDiasDeLoEnviado", "7"), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var dias) && dias >= 0 ? dias : 7;
        // Regla 5 y K3 2 y 10 (ADR-0004) — La sincronización: umbral del aviso de hora, red de la automática y bajada.
        UmbralDeDesfaseSeg = int.TryParse(Leer("FcUmbralDeDesfaseSeg", "300"), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var umbral) && umbral > 0 ? umbral : 300;
        // K2-1, respuesta 7 del PO — El aviso de espacio: MB libres del teléfono por debajo de los cuales se avisa.
        UmbralDeEspacioMb = int.TryParse(Leer("FcUmbralDeEspacioMb", "500"), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var espacio) && espacio >= 0 ? espacio : 500;
        SincronizacionAutomatica = PoliticaDeSincronizacion.LeerRed(Leer("FcSincronizacionAutomatica", "wifiYDatos")) ?? RedDeLaAutomatica.WifiYDatos;
        Bajada = PoliticaDeSincronizacion.LeerBajada(Leer("FcBajada", "manual")) ?? ModoDeBajada.Manual;
        // ADR-0004, K2-12 — La subida reanudable: qué tipos van por partes y el tamaño de la parte.
        Reanudable = UICascaron.Core.Outbox.ConfiguracionReanudable.Leer(
            Leer("FcReanudableTipos", UICascaron.Core.Outbox.ConfiguracionReanudable.TiposPorDefecto),
            Leer("FcReanudableParteKiB", "4096"));
        PantallasDeSesionEnElCascaron = string.Equals(Leer("FcPantallasDeSesion", "Contenido"), "Cascaron", StringComparison.OrdinalIgnoreCase);

        // ADR-0002, piezas B y A — El ingreso con cuenta y el desbloqueo. El .csproj ya rechazó un valor desconocido, Oidc
        // sin autoridad y las propiedades viejas (FcModoDeIngreso, FcOidcAutoridad sin FcIngreso).
        Piezas = new PiezasDeAutenticacion(PiezasDeAutenticacion.LeerIngreso(Leer("FcIngreso", "Ninguno")),
            PiezasDeAutenticacion.LeerDesbloqueo(Leer("FcDesbloqueo", "Ninguno")));
        Api = Piezas.Ingreso == ModoDeSesion.Api
            ? new ConfiguracionApi(new Uri(Leer("FcApiUrl", ReceptorUrl.ToString()).TrimEnd('/') + "/"))
            : null;
        Oidc = Piezas.Ingreso == ModoDeSesion.Oidc
            ? new ConfiguracionOidc(new Uri(Leer("FcOidcAutoridad", "").TrimEnd('/')), Leer("FcOidcClienteId", ParametrosDeSesion.ClienteIdPorDefecto),
                new Uri(ParametrosDeSesion.Redireccion), ParametrosDeSesion.Alcances)
            : null;
        EsquemaDeAlta = Leer("FcEsquemaDeAlta", "com.uicascaron.demo");
    }

    /// <summary>
    /// Primera entrada (el PO, 20/12/2026) — El esquema del enlace de alta «{esquema}://alta?codigo=…» que lleva el QR
    /// (-p:FcEsquemaDeAlta; por defecto, el ApplicationId). Ver Auth/EnlaceDeAlta.cs.
    /// </summary>
    public string EsquemaDeAlta { get; }

    /// <summary>ADR-0002 §2 — Las piezas de autenticación: el ingreso (-p:FcIngreso=Ninguno|Api|Oidc) y el desbloqueo (-p:FcDesbloqueo=Ninguno|Sistema).</summary>
    public PiezasDeAutenticacion Piezas { get; }

    /// <summary>
    /// ADR-0002, pieza B — La API del producto para el ingreso Api (-p:FcApiUrl, por defecto -p:FcReceptorUrl). null si
    /// -p:FcIngreso no es Api. En la demo, el receptor didáctico con --ingreso-api.
    /// </summary>
    public ConfiguracionApi? Api { get; }

    /// <summary>
    /// P4 — El emisor OIDC (-p:FcIngreso=Oidc con -p:FcOidcAutoridad y -p:FcOidcClienteId). null en los otros modos.
    /// Compila y queda sin verificar en la demo (ADR-0002 §2).
    /// </summary>
    public ConfiguracionOidc? Oidc { get; }

    /// <summary>dev, beta o prod. El canal es un puntero, no una versión (P7): cada canal es un índice distinto.</summary>
    public string Canal { get; }

    /// <summary>Raíz del servidor estático. El índice está en {CanalUrl}/{canal}/puente-{mayor}/indice.json (P2).</summary>
    public Uri CanalUrl { get; }

    /// <summary>Adonde el outbox envía las respuestas (en la demo, el receptor didáctico).</summary>
    public Uri ReceptorUrl { get; }

    /// <summary>
    /// Quién muestra el ingreso y el desbloqueo (-p:FcPantallasDeSesion). Por defecto, el contenido: su puerta de sesión
    /// (Content/Auth/PuertaDeSesion.razor) es la cara del login y se actualiza sin tienda; el canje, los tokens y el
    /// diálogo del sistema siguen en el cascarón (auth.session). true = las pantallas XAML del cascarón la tapan.
    /// </summary>
    public bool PantallasDeSesionEnElCascaron { get; }

    /// <summary>
    /// Cómo ingresa la persona con la cuenta: Formulario con Api, Navegador con Oidc, null sin cuenta (ADR-0002: ya no
    /// se configura aparte). Viaja al contenido en SesionInformada.ModoDeIngreso.
    /// </summary>
    public ModoDeIngreso? ModoDeIngreso => Piezas.ModoDeIngreso;

    /// <summary>
    /// Respuesta 9 del PO, K2-1 — Los días que el teléfono guarda los adjuntos de una fila después del Completo del
    /// servidor (-p:FcDiasDeLoEnviado, por app). 7 es un valor inicial sin medir. Cuando entre la configuración remota,
    /// pasa a ser un ajuste del administrador por app (Propuesta del expediente 0003, §3.3 «Cómo se activa»).
    /// </summary>
    public int DiasDeLoEnviado { get; }

    /// <summary>
    /// Regla 5 — Desde cuántos segundos de desfase con el servidor la persona ve «Revisá la hora del teléfono»
    /// (-p:FcUmbralDeDesfaseSeg). 300 es un valor inicial sin medir. Nunca bloquea la captura.
    /// </summary>
    public int UmbralDeDesfaseSeg { get; }

    /// <summary>
    /// K2-1, respuesta 7 del PO — Con menos MB libres que esto, la persona ve «Queda poco espacio en el teléfono: enviá lo
    /// pendiente» (-p:FcUmbralDeEspacioMb). 500 es un valor inicial sin medir. Nunca se borra lo pendiente.
    /// </summary>
    public int UmbralDeEspacioMb { get; }
    /// <summary>
    /// K3 2 — Con qué red envía sola la bandeja (-p:FcSincronizacionAutomatica=apagada|wifi|wifiYDatos). Por defecto
    /// wifiYDatos, lo que hacía la bandeja antes. Lo que elija la persona con sync.setAutomatic manda sobre esto.
    /// </summary>
    public RedDeLaAutomatica SincronizacionAutomatica { get; }
    /// <summary>
    /// ADR-0004, K2-12, K3 8 — Los adjuntos que suben por partes (-p:FcReanudableTipos, por defecto video; «ninguno» la
    /// apaga) y el tamaño de la parte (-p:FcReanudableParteKiB, 4096: valor inicial sin medir).
    /// </summary>
    public UICascaron.Core.Outbox.ConfiguracionReanudable Reanudable { get; }
    /// <summary>K3 10 — Cómo bajan los cambios del servidor (-p:FcBajada=automatica|manual). Por defecto manual.</summary>
    public ModoDeBajada Bajada { get; }
    /// <summary>keyId de la clave pública embebida (claves/publica-demo.pem).</summary>
    public string KeyId { get; }

    private static string Leer(string clave, string porDefecto) =>
        typeof(ConfiguracionDelCascaron).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == clave)?.Value is { Length: > 0 } valor ? valor : porDefecto;
}
