using System.Net;
using Npgsql;

namespace Apollo.Backend.Configuration;

public static class PostgresConnectionPolicy
{
    public static string Normalize(string connectionString) => Normalize(connectionString, allowUnverifiedDevTls: false);

    public static string Normalize(string connectionString, bool allowUnverifiedDevTls)
    {
        var settings=new NpgsqlConnectionStringBuilder(connectionString);
        bool loopback=settings.Host is "localhost" || IPAddress.TryParse(settings.Host,out var address) && IPAddress.IsLoopback(address);
        if(!loopback && settings.SslMode!=SslMode.VerifyFull)
        {
            if(!allowUnverifiedDevTls)
                throw new InvalidOperationException("Remote PostgreSQL connections require SSL Mode=VerifyFull and a trusted server certificate.");
            if(settings.SslMode==SslMode.Disable)
                settings.SslMode=SslMode.Prefer;
        }
        settings.IncludeErrorDetail=false;settings.LogParameters=false;settings.PersistSecurityInfo=false;
        settings.MaxPoolSize=Math.Min(settings.MaxPoolSize,64);
        if(settings.Timeout==0 || settings.Timeout>15)settings.Timeout=15;
        if(settings.CommandTimeout==0 || settings.CommandTimeout>30)settings.CommandTimeout=30;
        return settings.ConnectionString;
    }
}
