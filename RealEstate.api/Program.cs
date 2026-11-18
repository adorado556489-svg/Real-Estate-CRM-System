
using Microsoft.EntityFrameworkCore;
using RealEstate.infrastructure.data;
using RealEstate.domain.entities;

var builder = WebApplication.CreateBuilder(args);

// Database Configuration
builder.Services.AddDbContext<MasterCRMdbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("MasterCRM")
    ));

builder.Services.AddDbContext<TenantCRMdbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("TenantCRM")
    ));

// Add services to the container.
builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.MapOpenApi();

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.MapPost("/companies", async (
    Company company,
    MasterCRMdbContext db) =>
{
    db.Companies.Add(company);
    await db.SaveChangesAsync();

    return Results.Created(
        $"/companies/{company.CompanyId}",
        company
    );
});

app.MapPost("/devices", async (
    Device device,
    MasterCRMdbContext db) =>
{
    db.Devices.Add(device);
    await db.SaveChangesAsync();

    return Results.Created(
        $"/devices/{device.DeviceId}",
        device
    );
});

app.Run();
