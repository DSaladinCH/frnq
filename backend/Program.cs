using DSaladin.Frnq.Api;
using DSaladin.Frnq.Api.Auth;
using DSaladin.Frnq.Api.Group;
using DSaladin.Frnq.Api.Investment;
using DSaladin.Frnq.Api.Position;
using DSaladin.Frnq.Api.Quote;
using DSaladin.Frnq.Api.GeneralFee;
using DSaladin.Frnq.Api.Quote.Providers;
using DSaladin.Frnq.Api.Result;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DSaladin.Frnq.Api.Forecast;


WebApplicationBuilder builder = WebApplication.CreateBuilder(args);


// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
});

builder.Services.AddControllers()
	.AddJsonOptions(options =>
	{
		options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
		options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
	});
	
builder.Services.AddScoped<InvestmentManagement>();
builder.Services.AddScoped<ForecastManagement>();
builder.Services.AddScoped<PositionManagement>();
builder.Services.AddScoped<QuoteManagement>();
builder.Services.AddScoped<SplitAdjustment>();
builder.Services.AddScoped<GroupManagement>();
builder.Services.AddScoped<GeneralFeeManagement>();
builder.Services.AddScoped<AuthManagement>();
builder.Services.AddScoped<OidcManagement>();
builder.Services.AddHttpClient("oidc", client => client.Timeout = TimeSpan.FromSeconds(15));

// Add HTTP context accessor for AuthManagement
builder.Services.AddHttpContextAccessor();

// Add OIDC initialization service
builder.Services.AddHostedService<OidcInitializationService>();

// Health checks: /health reports Unhealthy (503) when the database cannot be reached
builder.Services.AddHealthChecks()
	.AddDbContextCheck<DatabaseContext>();

builder.Services.AddScoped<DatabaseProvider>();
builder.Services.AddScoped<YahooFinanceProvider>();
builder.Services.AddScoped<IFinanceProvider, YahooFinanceProvider>();
builder.Services.AddScoped<ProviderRegistry>();

// Configure automatic model validation
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
	options.InvalidModelStateResponseFactory = context =>
	{
		ModelError? firstError = context.ModelState
			.FirstOrDefault(e => e.Value?.Errors.Count > 0)
			.Value?.Errors.FirstOrDefault();

		if (firstError?.ErrorMessage != null && firstError.ErrorMessage.Contains('|'))
		{
			// Parse ResponseCode format: "CODE|Description"
			string[] parts = firstError.ErrorMessage.Split('|', 2);
			CodeDescriptionModel codeDescription = new CodeDescriptionModel(parts[0], parts[1]);
			return ApiResponse.Create(codeDescription, System.Net.HttpStatusCode.BadRequest).Response;
		}

		// Fallback to generic validation error
		string message = firstError?.ErrorMessage ?? "Validation failed";
		return ApiResponse.Create("VALIDATION_FAILED", message, System.Net.HttpStatusCode.BadRequest).Response;
	};
});

// Add JWT authentication
IConfigurationSection jwtSettings = builder.Configuration.GetSection("JwtSettings");
byte[] key = Encoding.ASCII.GetBytes(jwtSettings["SecretKey"]!);

builder.Services.AddAuthentication(options =>
{
	options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
	options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
	options.TokenValidationParameters = new TokenValidationParameters
	{
		ValidateIssuerSigningKey = true,
		IssuerSigningKey = new SymmetricSecurityKey(key),
		ValidateIssuer = true,
		ValidIssuer = jwtSettings["Issuer"],
		ValidateAudience = true,
		ValidAudience = jwtSettings["Audience"],
		ValidateLifetime = true,
		ClockSkew = TimeSpan.Zero
	};

	options.Events = new JwtBearerEvents
	{
		OnChallenge = async context =>
		{
			context.HandleResponse();
			
			context.Response.StatusCode = StatusCodes.Status401Unauthorized;
			await ApiResponses.Unauthorized401.Response.GetResultAsync(context.Response);
		},

		OnForbidden = async context =>
		{
			context.Response.StatusCode = StatusCodes.Status403Forbidden;
			await ApiResponses.Forbidden403.Response.GetResultAsync(context.Response);
		},

		OnAuthenticationFailed = context =>
		{
			// Do not write to the response here: this fires for any request with an
			// invalid/expired token, even on [AllowAnonymous] endpoints (e.g. login,
			// signup, refresh with a stale JWT still attached). Writing the response
			// here would race with the endpoint's own response and throw
			// "Headers are read-only, response has already started."
			// OnChallenge handles the 401 for endpoints that actually require auth.
			return Task.CompletedTask;
		}
	};
});

// Add CORS policy with configurable origins
string[] allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5173"];
builder.Services.AddCors(options =>
{
	options.AddPolicy("AppCorsPolicy", policy =>
	{
		policy.WithOrigins(allowedOrigins)
				.AllowAnyHeader()
				.AllowAnyMethod()
				.AllowCredentials(); // Required for cookies
	});
});

if (!builder.Environment.IsEnvironment("Testing"))
{
	string connectionString = builder.Configuration.GetConnectionString("DatabaseConnection") ?? throw new InvalidOperationException("Connection string 'DatabaseConnection' not found.");
	builder.Services.AddDbContext<DatabaseContext>(options =>
		options.UseNpgsql(connectionString));
}


WebApplication app = builder.Build();

if (!app.Environment.IsEnvironment("Testing"))
{
	using IServiceScope localScope = app.Services.CreateScope();
	DatabaseContext databaseContext = localScope.ServiceProvider.GetRequiredService<DatabaseContext>();
	databaseContext.Database.Migrate();
}


// Configure the HTTP request pipeline.
app.UseCors("AppCorsPolicy");
app.UseResponseCompression();

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
}

app.UseHttpsRedirection();

// Add authentication and authorization middleware
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

public partial class Program { }

