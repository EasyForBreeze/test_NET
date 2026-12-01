using System.Text;
using System.Text.Json.Serialization;
using Common.Caching;
using DataAccessLayer;
using DataAccessLayer.Entities;
using DataAccessLayer.Seeding;
using DataAccessLayer.UnitOfWork;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using WebApi.Auth;
using WebApi.Middleware;
using WebApi.RateLimiting;
using WebApi.Services;
using WebApi.Services.Analytics;
using WebApi.Services.Caching;
using WebApi.Services.Enrollments;
using WebApi.Services.Idempotency;
using WebApi.Services.Schedule;
using WebApi.Services.Waitlist;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

// решение: числа в теле принимаются только числами JSON. Режим Web по умолчанию принял бы
// "classId": "5", а контракт требует 400 на нечисловое значение.
builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

// решение: глобальный фильтр отменённых занятий оставлен намеренно, а запросы, которым нужны
// брони и очередь на отменённые занятия, снимают его явно через IgnoreQueryFilters. Поэтому
// предупреждение EF о фильтре на обязательной стороне связи отключено, а не висит на каждом старте.
builder.Services.AddDbContext<ClubDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Postgres"))
    .ConfigureWarnings(warnings => warnings.Ignore(
        CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(
        RedisConnectionOptions.Create(builder.Configuration.GetConnectionString("Redis")!)));

var cacheTtl = builder.Configuration.GetValue("Cache:DefaultTtl", TimeSpan.FromMinutes(5));

builder.Services.AddSingleton<ICacheService>(provider =>
    new RedisCacheService(provider.GetRequiredService<IConnectionMultiplexer>(), cacheTtl));

builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClubClock>();
builder.Services.AddSingleton(
    builder.Configuration.GetSection("RateLimiting").Get<UserRateLimitOptions>() ?? new UserRateLimitOptions());
builder.Services.AddSingleton<IUserRateLimiter, RedisUserRateLimiter>();

builder.Services.AddSingleton(
    builder.Configuration.GetSection("Idempotency").Get<IdempotencyOptions>() ?? new IdempotencyOptions());
builder.Services.AddSingleton<IdempotencyCleanup>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<IdempotencyCleanup>());

builder.Services.AddScoped<TransactionRunner>();
builder.Services.AddScoped<IdempotencyGuard>();
builder.Services.AddScoped<EnrollmentCardService>();
builder.Services.AddScoped<WaitlistPromoter>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<WaitlistService>();
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<AnalyticsService>();

builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

var jwtOptions = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()!;

builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton<AccessTokenService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI();

app.UseAuthentication();
// решение: лимит проверяется до авторизации, чтобы в счёт шли и запросы, которые получат 403:
// иначе пользователь без роли admin вызывает загруженность залов без ограничений.
app.UseMiddleware<UserRateLimitMiddleware>();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health");

app.Services.GetRequiredService<IConnectionMultiplexer>();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ClubDbContext>();

    await dbContext.Database.MigrateAsync();
    await DatabaseSeeder.SeedAsync(dbContext);
}

app.Run();

public partial class Program;
