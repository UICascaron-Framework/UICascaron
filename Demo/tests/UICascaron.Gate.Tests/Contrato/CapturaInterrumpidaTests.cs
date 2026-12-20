using System.Text.Json;
using UICascaron.Core.Contracts;
using UICascaron.Core.Contracts.Puente;
using UICascaron.Core.Fotos;

namespace UICascaron.Gate.Tests.Contrato;

/// <summary>
/// camera.pending (puente 2.4) — La supervivencia de la cámara no cambia el contrato: camera.capture sigue con
/// {maxLado?, calidad?} (un parámetro nuevo, aunque sea opcional, sería un mayor), y lo que contesta el cascarón a
/// camera.pending usa sólo los campos declarados (un campo nuevo obligaría al puente 2.5.0). La vista previa y el tope
/// son del componente del contenido.
/// </summary>
[TestFixture]
public class CapturaInterrumpidaTests
{
    private static readonly FotoCapturada Foto = new(IdDeFoto.Nuevo(), FotoCapturada.TipoJpeg, 1600, 1200, 1234, ReglaDeMiniatura.Prefijo + "AA==");

    [Test]
    [Description("camera.capture conserva sus dos parámetros opcionales; la vista previa no agrega ninguno")]
    public void CameraCaptureNoGanaParametros()
    {
        var metodo = TablaDeMetodos.Buscar("camera.capture")!;
        Assert.That(metodo.Parametros.Select(c => (c.Nombre, c.Opcional)),
            Is.EquivalentTo(new[] { ("maxLado", true), ("calidad", true) }));
    }

    [Test]
    [Description("Las tres respuestas de camera.pending ({}, {foto} y {perdida: true}) caben en los campos del contrato")]
    public void LasRespuestasDeCameraPendingSonDelContrato()
    {
        var declarados = TablaDeMetodos.Buscar("camera.pending")!.Respuesta.Select(c => c.Nombre).ToHashSet();
        var respuestas = new object[]
        {
            new { },
            new RespuestaDePendiente(Foto, null),
            new RespuestaDePendiente(null, true)
        };
        foreach (var respuesta in respuestas)
        {
            using var json = JsonDocument.Parse(JsonDelContrato.Escribir(respuesta));
            var campos = json.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            Assert.That(campos, Is.SubsetOf(declarados), json.RootElement.GetRawText());
        }

        using var recuperada = JsonDocument.Parse(JsonDelContrato.Escribir(new RespuestaDePendiente(Foto, null)));
        using var perdida = JsonDocument.Parse(JsonDelContrato.Escribir(new RespuestaDePendiente(null, true)));
        Assert.Multiple(() =>
        {
            Assert.That(recuperada.RootElement.GetProperty("foto").GetProperty("id").GetString(), Is.EqualTo(Foto.Id));
            Assert.That(recuperada.RootElement.TryGetProperty("perdida", out _), Is.False, "sin perdida cuando hay foto");
            Assert.That(perdida.RootElement.GetProperty("perdida").GetBoolean(), Is.True);
            Assert.That(perdida.RootElement.TryGetProperty("foto", out _), Is.False, "sin foto cuando se perdió");
        });
    }
}
