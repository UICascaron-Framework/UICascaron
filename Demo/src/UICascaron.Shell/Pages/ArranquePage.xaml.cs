using UICascaron.Core.Auth;
using UICascaron.Core.Contracts;
using UICascaron.Core.Red;
using UICascaron.Core.Update;
using UICascaron.Shell.Actualizacion;
using UICascaron.Shell.Catalogo;
using UICascaron.Shell.Data;
using UICascaron.Shell.Hosting;
using UICascaron.Shell.Sync;

namespace UICascaron.Shell.Pages;

/// <summary>
/// El arranque en frío, en orden:
///   1. abrir la base y comprobar su número de esquema (C-1: si no coincide, no arranca);
///   2. arrancar el monitor de red, restaurar la sesión (folio 038) y la sincronización del outbox (es del cascarón:
///      corre pase lo que pase con el contenido, P5);
///   3. preparar el arranque con el actualizador, ANTES de mostrar y sin red (P2): rollback por marca, retiradas,
///      activación de lo verificado en staging/, semilla en el primer arranque, WebView ≥ 94 (C-3);
///   4. ir a la pantalla que corresponde. La consulta al canal se lanza después, en segundo plano.
/// </summary>
public partial class ArranquePage : ContentPage
{
    private readonly IDb _db;
    private readonly ProveedorDelActualizador _proveedor;
    private readonly ContenidoActivo _contenido;
    private readonly ServicioDeSincronizacion _sincronizacion;
    private readonly SincronizadorDelOutbox _sincronizador;
    private readonly ConsultasDelCanal _consultas;
    private readonly IMonitorDeRed _red;
    private readonly ISesionDelUsuario _sesion;
    private bool _iniciado;

    public ArranquePage(IDb db, ProveedorDelActualizador proveedor, ContenidoActivo contenido,
        SincronizadorDelOutbox sincronizador, ConsultasDelCanal consultas, IMonitorDeRed red, ISesionDelUsuario sesion,
        ServicioDeSincronizacion sincronizacion)
    {
        _red = red;
        _sesion = sesion;
        InitializeComponent();
        // R-0008 — El nombre de la app (su ApplicationTitle), no el del framework.
        Title = NombreDeLaApp.Text = TitulosDelCascaron.Nombre(Microsoft.Maui.ApplicationModel.AppInfo.Current.Name);
        _db = db;
        _proveedor = proveedor;
        _contenido = contenido;
        _sincronizador = sincronizador;
        _sincronizacion = sincronizacion;
        _consultas = consultas;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_iniciado) return;
        _iniciado = true;
        Bitacora.Log("arranque: pantalla visible");

        try
        {
            var resultado = await Task.Run(PrepararAsync);
            Ir(resultado);
        }
        catch (TelefonoSinDesbloqueoException ex)
        {
            // ADR-0002 §2 — Con -p:FcDesbloqueo=Sistema, un teléfono que no cumple la regla no abre la app.
            Bitacora.Log("arranque: el teléfono no admite el desbloqueo con la seguridad del sistema — " + ex.Message);
            App.MostrarRaiz(App.Pantalla<EstadoTerminalPage>().Configurar(MotivoTerminal.SinDesbloqueoDelSistema, ex.Message));
        }
        catch (EsquemaIncompatibleException ex)
        {
            Bitacora.Error("arranque", ex);
            App.MostrarRaiz(App.Pantalla<EstadoTerminalPage>().Configurar(MotivoTerminal.EsquemaIncompatible, ex.Message));
        }
        catch (Exception ex)
        {
            Bitacora.Error("arranque", ex);
            App.MostrarRaiz(App.Pantalla<EstadoTerminalPage>().Configurar(MotivoTerminal.Error, ex.Message));
        }
    }

    private async Task<ResultadoDeArranque> PrepararAsync()
    {
        await _db.AbrirAsync();
        _red.Iniciar();                 // borrador §6 — antes que el sincronizador, que lee su estado
        await _sesion.IniciarAsync();   // P4 — SinCuenta, Bloqueada o Vencida; no toca la red. Con Sistema, puede no abrir
        await _sincronizacion.IniciarAsync();   // ADR-0004 — red de la automática y desfase guardado, antes del sincronizador
        _sincronizador.Iniciar();
        // ADR-0005, K2-2 — la configuración del equipo: punto seguro al arrancar y al terminar cada ronda.
        var equipo = IPlatformApplication.Current!.Services.GetService(typeof(UICascaron.Shell.Configuracion.ConfiguracionDelEquipo))
            as UICascaron.Shell.Configuracion.ConfiguracionDelEquipo;
        if (equipo is not null)
        {
            try { await equipo.IniciarAsync(); }
            catch (Exception ex) { Bitacora.Log("configuración: no se pudo iniciar: " + ex.Message); }
            _sincronizador.PasadaTerminada += () => _ = equipo.PuntoSeguroAsync("ronda");
            _ = equipo.PuntoSeguroAsync("arranque");
        }
        // ADR-0004, K2-6 — El trabajo de fondo de la bandeja: toma sync.segundoPlano y lo programa o lo cancela.
        if (IPlatformApplication.Current!.Services.GetService(typeof(TrabajoDeFondo)) is TrabajoDeFondo fondo)
        {
            try { await fondo.IniciarAsync(); }
            catch (Exception ex) { Bitacora.Log("fondo: no se pudo iniciar: " + ex.Message); }
            // D3 — La sesión pide la credencial del teléfono sólo con el envío con la app cerrada encendido.
            if (IPlatformApplication.Current.Services.GetService(typeof(ISesionDelUsuario)) is UICascaron.Shell.Auth.SesionDelUsuario sesionConCuenta
                && IPlatformApplication.Current.Services.GetService(typeof(EstadoDelSegundoPlano)) is EstadoDelSegundoPlano segundoPlano)
            {
                sesionConCuenta.SegundoPlanoEncendido = () => segundoPlano.Ajuste != UICascaron.Core.Sync.SegundoPlano.Apagado;
                // D3 — La configuración llega después del ingreso: al encenderse el ajuste, se pide si falta.
                fondo.SeEncendio += sesionConCuenta.AsegurarCredencialDeEquipo;
            }
            // D2 — El ajuste se toma apenas se aplica la configuración, no recién en la pasada siguiente.
            if (equipo is not null) equipo.Aplicada += () => _ = fondo.ReprogramarAsync();
        }

        foreach (var diferencia in ImplementacionesDelCatalogo.Diferencias())
            Bitacora.Log("catálogo: " + diferencia);

        var actualizador = await _proveedor.ObtenerAsync();
        var resultado = await actualizador.PrepararArranqueAsync();

        // Una sola vez por proceso: no hay activación en caliente (P2).
        _contenido.Fijar(resultado.Version, resultado.Directorio, resultado.Notas);
        foreach (var nota in resultado.Notas) Bitacora.Log("actualizador: " + nota);
        Bitacora.Log($"arranque: {resultado.Estado} {resultado.Version}");
        if (resultado.Version is { } version)
            await _db.AnotarVersionDeContenidoAsync(version.ToString(), "arranque");

        // R-0003 — Si el intent de arranque la pidió, cada método de lectura de la base con filas reales, con el
        // modelo compilado del dispositivo. No frena el arranque si falla: lo dice la bitácora.
        if (AutopruebaDeDatos.Pedida)
        {
            AutopruebaDeDatos.Pedida = false;
            try { await AutopruebaDeDatos.CorrerAsync(_db); }
            catch (Exception ex) { Bitacora.Error("autoprueba", ex); }
        }
        return resultado;
    }

    private void Ir(ResultadoDeArranque resultado)
    {
        switch (resultado.Estado)
        {
            case EstadoDeArranque.ContenidoListo:
                // La consulta del arranque en frío la lanza la pantalla de contenido cuando el contenido avisa «Listo»:
                // así queda fuera del camino crítico del primer render (P1, umbral TPR).
                App.MostrarRaiz(App.Pantalla<ContenidoPage>());
                Auth.PresentadorDeSesion.AlMostrarElContenido(_sesion.Actual);   // ADR-0002, pieza A
                break;

            case EstadoDeArranque.MotorDesactualizado:
                App.MostrarRaiz(App.Pantalla<WebViewViejoPage>());
                _consultas.ConsultarEnSegundoPlano(DisparadorDeConsulta.ArranqueEnFrio);
                break;

            case EstadoDeArranque.CascaronNoSoportado:
                App.MostrarRaiz(App.Pantalla<EstadoTerminalPage>().Configurar(MotivoTerminal.CascaronNoSoportado, string.Join("\n", resultado.Notas)));
                break;

            default:
                App.MostrarRaiz(App.Pantalla<EstadoTerminalPage>().Configurar(MotivoTerminal.SinContenidoSano, string.Join("\n", resultado.Notas)));
                _consultas.ConsultarEnSegundoPlano(DisparadorDeConsulta.ArranqueEnFrio);
                break;
        }
    }
}
