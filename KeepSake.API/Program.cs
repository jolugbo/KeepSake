using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using KeepSake.Domain;
using KeepSake.API.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .WriteTo.File("Logs/log-.txt", rollingInterval: RollingInterval.Day)
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog();
    var photoStoragePath = builder.Configuration["PhotoStorage:Path"];
    var defaultPhotoPath = Path.Combine(
        builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot"),
        "event-photos");
    Directory.CreateDirectory(string.IsNullOrWhiteSpace(photoStoragePath)
        ? defaultPhotoPath
        : Path.GetFullPath(photoStoragePath));

    builder.Services.AddDbContext<KeepSakeDbContext>(options =>
    {
        var connectionString = builder.Configuration.GetConnectionString("KeepSakeDb")
            ?? throw new InvalidOperationException("KeepSakeDb PostgreSQL connection string is not configured.");
        options.UseNpgsql(connectionString, postgresOptions =>
        {
            postgresOptions.CommandTimeout(60);
            postgresOptions.EnableRetryOnFailure(
                maxRetryCount: 3,
                maxRetryDelay: TimeSpan.FromSeconds(5),
                errorCodesToAdd: null);
        });
        if (builder.Environment.IsDevelopment())
        {
            options.EnableDetailedErrors();
        }
    });

    builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<KeepSakeDbContext>()
    .AddDefaultTokenProviders();

    var signingKey = JwtSigningKey.Load(builder.Configuration, builder.Environment);
    builder.Services.AddSingleton(signingKey);
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    }).AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "KeepSake.Api",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "KeepSake.Client",
            IssuerSigningKey = signingKey.Key,
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var issuedStamp = context.Principal?.FindFirst("AspNet.Identity.SecurityStamp")?.Value;
                var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var user = userId is null ? null : await userManager.FindByIdAsync(userId);
                if (issuedStamp is null || user is null || !string.Equals(user.SecurityStamp, issuedStamp, StringComparison.Ordinal))
                    context.Fail("This session has been revoked.");
            }
        };
    });
    builder.Services.AddAuthorization();
    builder.Services.AddSingleton<SmtpEmailSender>();
    builder.Services.AddScoped<NotificationService>();
    builder.Services.AddHostedService<EmailDispatcher>();
    builder.Services.AddSingleton<ProofStorage>();
    builder.Services.AddSingleton<LocalPhotoStorage>();
    builder.Services.AddSingleton<PrivatePhotoStorage>();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<OrderAccess>();
    builder.Services.AddScoped<CustomerAccounts>();
    builder.Services.AddScoped<EventCopies>();
    builder.Services.AddScoped<PhotoLibrary>();
    builder.Services.AddScoped<PhotoIntake>();
    builder.Services.AddHttpClient<PaystackPaymentService>();
    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.CustomSchemaIds(type => type.FullName?.Replace('+', '.') ?? type.Name);
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "Event Keepsakes Platform API",
            Version = "v1",
            Description = "Backend API for keepsake products, events, orders, payments, photos, proofs and print delivery."
        });
        var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        if (File.Exists(xmlPath)) options.IncludeXmlComments(xmlPath);
        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "Bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Enter: Bearer {your JWT}"
        });
        options.AddSecurityRequirement(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = []
        });
    });
    builder.Services.AddHealthChecks();
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        void PerAddress(string policy, int limit, int minutes) => options.AddPolicy(policy, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                $"{policy}:{httpContext.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(minutes), QueueLimit = 0 }));
        // Guests at a venue usually share one internet address, so these limits are per venue, not per person.
        PerAddress("guest-photo-upload", 600, 10);
        PerAddress("travel-book-upload", 200, 10);
        PerAddress("photographer-upload", 1200, 10);
        PerAddress("order-upload", 1200, 10);
        PerAddress("account", builder.Configuration.GetValue("RateLimits:AccountRequestsPer5Minutes", 20), 5);
    });
    builder.Services.AddCors(options =>
    {
        options.AddDefaultPolicy(policy =>
        {
            var allowedOrigins = builder.Configuration
                .GetSection("Cors:AllowedOrigins")
                .Get<string[]>() ?? ["http://localhost:5173", "http://localhost:4200", "http://172.18.64.1:5173"];
            policy.WithOrigins(allowedOrigins)
                .AllowAnyMethod()
                .AllowAnyHeader();
        });
    });
    var app = builder.Build();
    app.UseSerilogRequestLogging();
    // The API description lists every endpoint, so it is only published while developing.
    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Event Keepsakes API v1");
            options.RoutePrefix = "swagger";
        });
    }
    app.UseRouting();
    app.UseCors();
    app.UseHttpsRedirection();
    app.UseStaticFiles();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapControllers();
    app.MapHealthChecks("/health");

    using (var scope = app.Services.CreateScope())
    {
        var context = scope.ServiceProvider.GetRequiredService<KeepSakeDbContext>();
        var resetting = args.Contains(DatabaseSetup.ResetArgument);
        if (resetting) await DatabaseSetup.ResetAsync(context, app.Environment);
        await context.Database.MigrateAsync();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { "SuperAdmin", "Admin", "Owner", "Guest", "Designer" })
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));

        if (!await context.Products.AnyAsync())
        {
            context.Products.AddRange(
                new Product { Name = "Pre-Event Magazine", Type = ProductType.PreEventMagazine, BasePrice = 4000, MinimumQuantity = 100, Description = "A4 portrait softcover magazine, stapled. Minimum order 100 copies." },
                new Product { Name = "Post-Event Magazine", Type = ProductType.PostEventMagazine, BasePrice = 0, Description = "A4 portrait post-event magazine. Price to be confirmed." },
                new Product { Name = "Hardcover Event Photobook", Type = ProductType.HardcoverPhotobook, BasePrice = 60000, Description = "A4 portrait hardcover event photobook. Choose 24, 36, or 48 pages." },
                new Product { Name = "Travel Book", Type = ProductType.TravelBook, BasePrice = 60000, Description = "A4 portrait hardcover travel keepsake. Choose 24, 36, or 48 pages." });
            await context.SaveChangesAsync();
        }
        await ProductPricing.MoveOptionsToDatabaseAsync(context);
        await DatabaseSetup.SeedAdminAsync(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(), app.Configuration);
        if (resetting)
        {
            Log.Information("The database is ready for a fresh test. Start the API normally to use it.");
            return;
        }
    }

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    await Log.CloseAndFlushAsync();
}
