using System.Text.Json.Serialization;
using Calcpad.S3Server.Data;
using Calcpad.S3Server.Models;
using Calcpad.S3Server.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Calcpad.S3Server
{
    public static class Program
    {
        public const string AdminOnly = "AdminOnly";
        private const int MinSecretLength = 32;

        public static async Task Main(string[] args)
        {
            await using var app = await BuildAsync(args);
            await app.RunAsync();
        }

        /// <summary><paramref name="configure"/> lets tests replace services.</summary>
        public static async Task<WebApplication> BuildAsync(string[] args, Action<IServiceCollection>? configure = null)
        {
            var builder = WebApplication.CreateBuilder(args);
            var config = builder.Configuration;

            var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
            if (jwt.Secret.Length < MinSecretLength || AuthService.IsPlaceholder(jwt.Secret))
                throw new InvalidOperationException($"Jwt__Secret must be a random value of at least {MinSecretLength} characters.");

            var s3 = config.GetSection("S3").Get<S3Options>() ?? new S3Options();
            var dbPath = config["Data:Path"] ?? Path.Combine(AppContext.BaseDirectory, "data", "s3server.db");
            Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);

            builder.Services.AddSingleton(jwt);
            builder.Services.AddSingleton<IObjectStore>(new S3ObjectStore(s3));
            builder.Services.AddSingleton<ILockStore, DbLockStore>();
            builder.Services.AddSingleton<IModuleStore, DbModuleStore>();
            builder.Services.AddSingleton<ObjectService>();
            builder.Services.AddDbContext<S3ServerDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddScoped<AuthService>();
            builder.Services.AddScoped<BucketAccess>();
            builder.Services.AddScoped<PersonalBuckets>();
            builder.Services.AddControllers()
                .AddApplicationPart(typeof(Program).Assembly)
                .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(o =>
                {
                    o.MapInboundClaims = false;
                    o.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = jwt.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwt.Audience,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = jwt.SigningKey
                    };
                    // The token can outlive a demotion, deactivation, or deletion.
                    o.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async context =>
                        {
                            var auth = context.HttpContext.RequestServices.GetRequiredService<AuthService>();
                            if (!await auth.RefreshRoleAsync(context.Principal!))
                                context.Fail("The user no longer exists or is inactive.");
                        }
                    };
                });
            builder.Services.AddAuthorizationBuilder()
                .AddPolicy(AdminOnly, p => p.RequireClaim(AuthService.RoleClaim, ((int)UserRole.Admin).ToString()));
            configure?.Invoke(builder.Services);

            var app = builder.Build();

            using (var scope = app.Services.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<S3ServerDbContext>().Upgrade();
                await scope.ServiceProvider.GetRequiredService<AuthService>()
                    .SeedAdminAsync(config["Admin:Username"], config["Admin:Password"], app.Logger);
            }

            app.UseAuthentication();
            app.UseAuthorization();
            app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
            app.MapControllers();
            return app;
        }
    }
}
