using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ReactPosApi.Data;
using ReactPosApi.Models;
using ReactPosApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
// Schema names: a type nested in a controller is named after it (CatalogControllerProductDto), so two controllers
// can each have their own ProductDto / LineDto without stopping Swagger
static string SwaggerSchemaId(Type t)
{
    var name = t.IsGenericType ? t.Name.Split('`')[0] + string.Concat(t.GetGenericArguments().Select(SwaggerSchemaId)) : t.Name;
    return t.DeclaringType != null && !t.IsGenericParameter ? SwaggerSchemaId(t.DeclaringType) + name : name;
}
builder.Services.AddSwaggerGen(c => c.CustomSchemaIds(SwaggerSchemaId));
builder.Services.AddMemoryCache();

// Register application services
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, TenantProvider>();
builder.Services.AddScoped<IFileService, FileService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IRolePermissionService, RolePermissionService>();
builder.Services.AddScoped<IBrandService, BrandService>();
builder.Services.AddScoped<IUnitService, UnitService>();
builder.Services.AddScoped<IWarrantyService, WarrantyService>();
builder.Services.AddScoped<IWarrantedItemsService, WarrantedItemsService>();   // Sales > Warranted items
builder.Services.AddScoped<IDeviceUnitService, DeviceUnitService>();   // Mobile Stock In (phones by serial / IMEI)
builder.Services.AddScoped<IAccessoryStockService, AccessoryStockService>();   // Accessories Stock In (items by quantity)
builder.Services.AddScoped<IStorefrontService, StorefrontService>();   // the public website's inventory (api/storefront)
builder.Services.AddScoped<IWebsiteProductService, WebsiteProductService>();   // Inventory > Website Products (what the website lists)
builder.Services.AddScoped<ISaleService, SaleService>();
builder.Services.AddScoped<ISalesReturnService, SalesReturnService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IFormFieldConfigService, FormFieldConfigService>();

// Tenant Menu Configuration
builder.Services.AddScoped<ITenantMenuService, TenantMenuService>();

// Expenses
builder.Services.AddScoped<IExpenseCategoryService, ExpenseCategoryService>();
builder.Services.AddScoped<IExpenseService, ExpenseService>();

// WhatsApp Cloud API
builder.Services.AddHttpClient<IWhatsAppService, WhatsAppService>();

// AI Agent Service
builder.Services.AddScoped<IAgentToolExecutor, AgentToolExecutor>();
builder.Services.AddHttpClient<IAgentService, AgentService>();

// EF Core - Microsoft SQL Server
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")!;
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString));   // no retrying strategy: the app opens its own transactions

// JWT Authentication
var jwtKey = builder.Configuration["Jwt:Key"]!;
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };
});

// CORS - allow React frontend
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReactApp", policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://localhost:3001",
                "http://localhost:3002",
                "http://localhost:3000",
                "http://localhost:4173",
                "http://192.168.1.8:3000",
                "http://reactapp.asyntexconsultancy.com",
                "https://reactapp.asyntexconsultancy.com",
                "https://frontapp.asyntexconsultancy.com",
                "http://frontapp.asyntexconsultancy.com",
                "https://aanduwholesellerllc.com",
                "http://aanduwholesellerllc.com",
                "https://OneTouchAutomationPOS.asyntexconsultancy.com",
                "http://OneTouchAutomationPOS.asyntexconsultancy.com",
                "https://faizmart.co.uk",
                "http://faizmart.co.uk",
                // Nova Mobiles frontend (reading phones by USB needs the https one)
                "https://NovaMobiles.aanduwholesellerllc.com",
                "http://NovaMobiles.aanduwholesellerllc.com",
                // Nova Phones frontend on its own domain
                "https://POS.novaphonesbwp.com",
                "http://POS.novaphonesbwp.com",
                // generic POS frontend
                "https://Demopos.asyntexconsultancy.com",
                "http://Demopos.asyntexconsultancy.com"
            )
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
    // the public website: read-only stock, no credentials, so any site may read it (Controllers/INVT/StorefrontController.cs)
    options.AddPolicy("Storefront", policy => policy.AllowAnyOrigin().AllowAnyHeader().WithMethods("GET"));
});

// Default port 5000 (can be overridden via ASPNETCORE_URLS env variable)
if (!builder.Configuration.GetSection("ASPNETCORE_URLS").Exists() &&
    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    //builder.WebHost.UseUrls("http://0.0.0.0:5000");
}

var app = builder.Build();


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowReactApp");
// the website's stock is always the shop set in Storefront:TenantId, whatever the request says (TenantProvider reads the header)
var storefrontTenant = builder.Configuration.GetValue<int?>("Storefront:TenantId") ?? 0;
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/storefront"))
        context.Request.Headers["X-Tenant-Id"] = storefrontTenant.ToString();
    await next();
});
// the books are locked up to a date: a change to an entry on or before it is refused with its reason (Services/LedgerPoster.cs)
app.Use(async (context, next) =>
{
    try { await next(); }
    catch (ReactPosApi.Models.LedgerLockedException e) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { message = e.Message });
    }
});
app.UseStaticFiles(); // serve wwwroot/uploads
app.UseAuthentication();
app.UseMiddleware<FrozenAccountMiddleware>(); // a frozen user is signed out on their next request
app.UseAuthorization();
app.MapControllers();

// Database: created from the model when new, then the module scripts (Data/DatabaseSetup.cs); the default company
// and its SuperAdmin (admin@gmail.com) are created once
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    const string DefaultAdminEmail = "admin@gmail.com";   // first sign-in: admin@gmail.com / admin123
    DatabaseSetup.Apply(db);
    // pictures of iPhone models, and iPhone products received before them get theirs (Services/INVT/PhoneImageCatalog.cs)
    PhoneImageCatalog.SeedAsync(db).GetAwaiter().GetResult();
    PhoneImageCatalog.BackfillAsync(db, app.Configuration["ProductCatalog:ImageBaseUrl"]).GetAwaiter().GetResult();
    // categories, brands and units of a phone and accessories shop, for companies made before they came (Services/INVT/ShopLookupSeed.cs)
    ShopLookupSeed.SeedAllAsync(db).GetAwaiter().GetResult();

    // Use IgnoreQueryFilters() because there's no authenticated user at startup
    var adminExists = db.Parties.IgnoreQueryFilters().NotDeleted().Any(p => p.Email == DefaultAdminEmail && p.Role == "SuperAdmin");
    if (!adminExists)
    {
        var defaultTenant = new Tenant { Name = "System Admin", Email = DefaultAdminEmail, IsActive = true, CreatedAt = DateTime.UtcNow };
        db.Tenants.Add(defaultTenant);
        db.SaveChanges();
        db.Parties.Add(new Party
        {
            FullName = "Admin", Email = DefaultAdminEmail, PasswordHash = BCrypt.Net.BCrypt.HashPassword("admin123"),
            Role = "SuperAdmin", IsActive = true, TenantId = defaultTenant.Id, CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
    }

    // default form field configurations of the default company
    var seedTenant = db.Tenants.FirstOrDefault(t => t.Email == DefaultAdminEmail);
    if (seedTenant != null)
        scope.ServiceProvider.GetRequiredService<IFormFieldConfigService>().SeedDefaultsAsync(seedTenant.Id).GetAwaiter().GetResult();
}

app.Run();
