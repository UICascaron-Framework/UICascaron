using System.Globalization;
using UICascaron.Content;
using UICascaron.Content.Auth;
using UICascaron.Content.Bridge;
using UICascaron.Content.Red;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

// Punto de entrada del contenido. Corre dentro del HybridWebView del cascarón, como Blazor WebAssembly.

// La cultura de la PoC es es-AR: números y fechas se muestran así en todas las pantallas.
var cultura = CultureInfo.GetCultureInfo("es-AR");
CultureInfo.DefaultThreadCurrentCulture = cultura;
CultureInfo.DefaultThreadCurrentUICulture = cultura;

// T1-8 — El ensamblado de la app, para ContentInfo (versión, nombre y declaración).
ContentInfo.Usar(typeof(App).Assembly);

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// El puente: un cliente (arma los sobres) y una sesión (handshake, capacidades, eventos). En WebAssembly
// hay un solo usuario por página, así que «scoped» equivale a una instancia por arranque del contenido.
builder.Services.AddScoped<BridgeClient>();
builder.Services.AddScoped<BridgeSession>();

// Folio 038 — Estado de red y política de acciones (Red/), sesión del usuario (Auth/). Los dos escuchan los eventos
// del cascarón por BridgeSession.EventoRecibido y nunca ven tokens (P3).
builder.Services.AddScoped<EstadoDeRedDelContenido>();
// ADR-0005 — La configuración en dos capas que informa el cascarón (página «Ajustes»).
builder.Services.AddScoped<UICascaron.Content.Configuracion.ConfiguracionDelContenido>();
// El PO, 20/12/2026 (pregunta 5) — El tema del usuario (ui.tema) en html[data-theme] (js/tema.js del Kit).
builder.Services.AddScoped<UICascaron.Content.Configuracion.TemaDelContenido>();
builder.Services.AddScoped<SesionDelContenido>();
builder.Services.AddScoped<Foco>();

// Las pantallas de la PoC no tienen casos de uso propios: guardan documentos y formularios por el puente (P5) y el
// formulario lo valida DefinicionValidator, guiado por la definición (P1). Una app agrega acá sus servicios.

await builder.Build().RunAsync();
