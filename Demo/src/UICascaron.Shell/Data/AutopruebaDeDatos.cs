namespace UICascaron.Shell.Data;

/// <summary>
/// R-0003 — Autoprueba de datos del cascarón. Las consultas precompiladas de EF (<c>--precompile-queries</c>, modelo de
/// <c>Data/Compilado/</c>) sólo corren en el dispositivo: las suites no compilan el cascarón. Un conversor mal casteado
/// compila, y falla recién al materializar la primera fila (así quedó el outbox sin enviar en la T1-4). Esta autoprueba
/// llama a CADA método de lectura de <see cref="IDb"/> y exige al menos una fila: con cero filas, un modelo roto pasaría.
///
/// Se pide al arrancar con un extra del intent (Android: <c>am start … --ez fc_autoprueba true</c>; <c>guion.sh
/// autoprueba</c>), después de abrir la base y antes de mostrar el contenido. Necesita algo por enviar en el outbox
/// (por ejemplo, un formulario registrado sin red); los documentos y la configuración los escribe ella misma, y borra
/// su documento al terminar. Escribe en la bitácora una línea por método y al final «autoprueba: OK» o «FALLA».
/// Gate.Tests (AutopruebaDeDatosTests) controla que no quede afuera ningún método de lectura de IDb.
/// </summary>
public static class AutopruebaDeDatos
{
    /// <summary>La pidió el intent de arranque (MainActivity).</summary>
    public static bool Pedida { get; set; }

    private const string Coleccion = "autoprueba";
    private const string Clave = "autoprueba.marca";

    /// <summary>Los métodos de lectura de IDb que ejercita. Gate.Tests los compara con IDb.cs.</summary>
    public static IReadOnlyList<string> MetodosCubiertos { get; } =
    [
        nameof(IDb.ObtenerDocumentoAsync),
        nameof(IDb.ListarDocumentosAsync),
        nameof(IDb.ListarOutboxSinEnviarAsync),
        nameof(IDb.ListarOutboxParaEstadosAsync),
        nameof(IDb.ContarOutboxAsync),
        nameof(IDb.ContarOutboxDeAsync),
        nameof(IDb.ContarPendientesDeOtrosAsync),
        nameof(IDb.ObtenerFilaDeOutboxAsync),
        nameof(IDb.ContarParaComprobanteAsync),
        nameof(IDb.ObtenerDefinicionAsync),
        nameof(IDb.ListarDefinicionesAsync),
        nameof(IDb.UltimosEventosDeContenidoAsync),
        nameof(IDb.LeerConfiguracionAsync),
        nameof(IDb.ListarAjustesAsync),
    ];

    public static async Task<bool> CorrerAsync(IDb db, CancellationToken ct = default)
    {
        var fallas = 0;
        var ok = 0;

        async Task Probar(string metodo, Func<Task<int>> lectura)
        {
            try
            {
                var filas = await lectura();
                if (filas >= 1) { ok++; Bitacora.Log($"autoprueba: {metodo} ok ({filas} filas)"); }
                else { fallas++; Bitacora.Log($"autoprueba: {metodo} FALLA: 0 filas (sin filas no se materializa nada)"); }
            }
            catch (Exception ex)
            {
                fallas++;
                Bitacora.Error($"autoprueba: {metodo} FALLA", ex);
            }
        }

        // Lo que la autoprueba se escribe a sí misma: un documento y una clave de configuración.
        await db.GuardarDocumentoAsync(Coleccion, "fila", 1, "{\"autoprueba\":true}", null, ct);
        await db.EscribirConfiguracionAsync(Clave, DateTimeOffset.UtcNow.ToString("O"), ct);

        await Probar(nameof(IDb.ObtenerDocumentoAsync), async () => await db.ObtenerDocumentoAsync(Coleccion, "fila", ct) is null ? 0 : 1);
        await Probar(nameof(IDb.ListarDocumentosAsync), async () => (await db.ListarDocumentosAsync(Coleccion, ct)).Count);
        await Probar(nameof(IDb.ListarOutboxSinEnviarAsync), async () => (await db.ListarOutboxSinEnviarAsync(ct)).Count);
        await Probar(nameof(IDb.ListarOutboxParaEstadosAsync), async () => (await db.ListarOutboxParaEstadosAsync(0, ct)).Count);
        await Probar(nameof(IDb.ContarOutboxAsync), async () => (await db.ContarOutboxAsync(ct)).Pendientes);
        // ADR-0004 — El conteo del comprobante: con un dueño corren las tres consultas (pendientes, en revisión, otros).
        await Probar(nameof(IDb.ContarParaComprobanteAsync), async () =>
        {
            var fila = (await db.ListarOutboxSinEnviarAsync(ct)).FirstOrDefault();
            var (pendientes, enRevision, otros) = await db.ContarParaComprobanteAsync(fila?.Dueno ?? "", ct);
            return pendientes + enRevision + otros;
        });
        await Probar(nameof(IDb.ObtenerFilaDeOutboxAsync), async () =>
        {
            // 02 §2.9 — La fila por su clave (la usa outbox.anular); con la clave de una fila real, para que la consulta corra.
            var fila = (await db.ListarOutboxSinEnviarAsync(ct)).FirstOrDefault();
            return await db.ObtenerFilaDeOutboxAsync(fila?.ClaveIdempotencia ?? "", ct) is null ? 0 : 1;
        });
        await Probar(nameof(IDb.ContarOutboxDeAsync), async () =>
        {
            // El dueño de la fila pendiente (en el modo sin cuenta, el id de la instalación). Con null, ContarOutboxDeAsync
            // delega en ContarOutboxAsync y su propia consulta no corre: eso no cuenta como cubierto.
            var fila = (await db.ListarOutboxSinEnviarAsync(ct)).FirstOrDefault();
            if (fila?.Dueno is null)
            {
                Bitacora.Log("autoprueba: ContarOutboxDeAsync sin cubrir: hace falta una fila del outbox con dueño");
                return 0;
            }
            return (await db.ContarOutboxDeAsync(fila.Dueno, ct)).Pendientes;
        });
        await Probar(nameof(IDb.ContarPendientesDeOtrosAsync), async () =>
        {
            // Visto desde un dueño que no existe, toda fila pendiente es de otro: cuenta si hay al menos una.
            var fila = (await db.ListarOutboxSinEnviarAsync(ct)).FirstOrDefault(f => f.Estado == EstadoDeFila.Pendiente);
            if (fila is null)
            {
                Bitacora.Log("autoprueba: ContarPendientesDeOtrosAsync sin cubrir: hace falta una fila pendiente");
                return 0;
            }
            return await db.ContarPendientesDeOtrosAsync("autoprueba:" + Guid.NewGuid().ToString("N"), ct);
        });
        await Probar(nameof(IDb.ListarDefinicionesAsync), async () => (await db.ListarDefinicionesAsync(null, ct)).Count);
        await Probar(nameof(IDb.ListarDefinicionesAsync) + "(id)", async () =>
        {
            // Cada rama de un método con parámetro opcional, por separado: con null, la consulta precompilada fallaba.
            var primera = (await db.ListarDefinicionesAsync(null, ct)).FirstOrDefault();
            return primera is null ? 0 : (await db.ListarDefinicionesAsync(primera.EncuestaId, ct)).Count;
        });
        await Probar(nameof(IDb.ObtenerDefinicionAsync), async () =>
        {
            var primera = (await db.ListarDefinicionesAsync(null, ct)).FirstOrDefault();
            return primera is null ? 0 : await db.ObtenerDefinicionAsync(primera.EncuestaId, primera.Version, ct) is null ? 0 : 1;
        });
        await Probar(nameof(IDb.UltimosEventosDeContenidoAsync), async () => (await db.UltimosEventosDeContenidoAsync(5, ct)).Count);
        await Probar(nameof(IDb.LeerConfiguracionAsync), async () => await db.LeerConfiguracionAsync(Clave, ct) is null ? 0 : 1);
        await Probar(nameof(IDb.ListarAjustesAsync), async () => (await db.ListarAjustesAsync(ct)).Count);

        await db.BorrarDocumentoAsync(Coleccion, "fila", ct);

        var total = MetodosCubiertos.Count + 1; // ListarDefinicionesAsync se prueba con null y con un id
        Bitacora.Log(fallas == 0 && ok == total
            ? $"autoprueba: OK ({ok} de {total} métodos de lectura con filas)"
            : $"autoprueba: FALLA ({ok} de {total} métodos de lectura con filas)");
        return fallas == 0 && ok == total;
    }
}
