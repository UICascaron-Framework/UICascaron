using UICascaron.Core.Red;

namespace UICascaron.Shell.Hosting;

/// <summary>
/// T1-6, faltante 1 de §6.6 — Las acciones del negocio que declara la app, con su clase y sus requisitos, y los
/// endurecimientos que la app pide sobre las del framework (sólo endurecer: relajar no se aplica). El cascarón las
/// suma a <see cref="AccionesDelFramework"/> y el manifiesto del contenido puede endurecerlas otra vez.
/// </summary>
/// <param name="Acciones">Sin métodos del puente: se ejecutan con acciones.ejecutar.</param>
/// <param name="Endurecidas">Id de acción → clase más estricta. Null = ninguno.</param>
public sealed record AccionesDeLaApp(IReadOnlyList<AccionDeclarada> Acciones, IReadOnlyDictionary<string, ClaseDeAccion>? Endurecidas = null)
{
    public static AccionesDeLaApp Ninguna { get; } = new([]);
}

/// <summary>
/// Las acciones de la PoC mínima: el caso del acta de §6.6, en chico, con una acción de cada clase nueva.
/// - Consultar actas es leer documentos: no es una acción (nunca se bloquea).
/// - «actas.alta»: SoloEnLinea. Un rechazo tardío es caro: sin servidor, no.
/// - «actas.altaConPlan»: EncolableConDatosVigentes. Sin red se encola si el plan del día se bajó hace menos de
///   <see cref="VigenciaDelPlan"/>; con el plan vencido o sin bajar, se bloquea con motivo.
/// - «jornada.terminar»: SoloEnLinea y además con el outbox vacío (el «terminé» de RelevamientoVial).
/// Cada app real declara las suyas en su MauiProgram; ésta es la de la PoC.
/// </summary>
public static class AccionesDeLaPoc
{
    /// <summary>Corta a propósito, para poder ver el vencimiento en un recorrido. Una app real usa la de su negocio.</summary>
    public static readonly TimeSpan VigenciaDelPlan = TimeSpan.FromMinutes(5);

    public const string AltaDeActa = "actas.alta";
    public const string AltaDeActaConPlan = "actas.altaConPlan";
    public const string TerminarJornada = "jornada.terminar";

    public static AccionesDeLaApp Declarar() => new(
    [
        new(AltaDeActa, ClaseDeAccion.SoloEnLinea, [],
            "Dar de alta un acta: necesita el servidor ahora (un rechazo tardío es caro)."),
        new(AltaDeActaConPlan, ClaseDeAccion.EncolableConDatosVigentes, [],
            "Dar de alta un acta según el plan del día: sin red se encola si el plan está vigente.",
            new RequisitosDeAccion([new VigenciaRequerida("plan", VigenciaDelPlan)])),
        new(TerminarJornada, ClaseDeAccion.SoloEnLinea, [],
            "«Terminé»: sólo con conexión y sin envíos propios pendientes (las cartas muertas se ven aparte y no lo frenan).",
            new RequisitosDeAccion(OutboxVacio: true))
    ]);
}
