namespace OfficeSonos.Api.Hosting;

public static class HttpsRedirectionExtensions
{
    public static void UseHttpsRedirectionInDevelopment(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseHttpsRedirection();
        }
    }
}
