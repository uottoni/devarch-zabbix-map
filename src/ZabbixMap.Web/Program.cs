// Entrega os arquivos estáticos do app WebAssembly. TLS e domínio ficam no proxy à frente (Traefik, no Dokploy).
var app = WebApplication.CreateBuilder(args).Build();

app.Use((context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    return next(context);
});
// Compressão, ETag e cache conforme o manifesto gerado no publish.
app.MapStaticAssets();
app.MapFallbackToFile("index.html");
app.Run();
