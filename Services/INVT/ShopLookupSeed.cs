using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

/// <summary>
/// The categories, brands and units of a shop that sells phones and accessories. Each company gets them when it is
/// created and on start (for companies made before this). Inventory > Category / Brands / Units are not in the menu
/// on this branch, so the lists are ready made. One that is there already, or that was deleted, is not added again.
/// The System Admin company (admin@gmail.com) gets none.
/// </summary>
public static class ShopLookupSeed
{
    public const string SystemAdminEmail = "admin@gmail.com";

    public static readonly string[] Categories =
    {
        // no "Mobile Phones" or "Accessories": the shop does not want them (phones get no category)
        "Tablets", "Smart Watches", "Chargers & Adapters", "Cables", "Handsfree & Earphones",
        "Earbuds & AirPods", "Headphones", "Bluetooth Speakers", "Power Banks", "Back Covers & Cases", "Screen Protectors",
        "Memory Cards & USB", "Car Accessories", "Phone Holders & Stands", "Spare Parts",
    };

    public static readonly string[] Brands =
    {
        "Apple", "Samsung", "Vivo", "Oppo", "Xiaomi", "Redmi", "Realme", "Infinix", "Tecno", "itel", "OnePlus", "Google",
        "Huawei", "Honor", "Nokia", "Motorola", "Sony", "Anker", "Baseus", "Ugreen", "Joyroom", "Remax", "Ronin", "Audionic",
        "Faster", "Space", "JBL", "Generic",
    };

    /// <summary>(value, label)</summary>
    public static readonly (string Value, string Label)[] Units =
    {
        ("pcs", "Pieces"), ("box", "Box"), ("pack", "Pack"), ("pair", "Pair"), ("set", "Set"), ("dozen", "Dozen"),
    };

    /// <summary>Brands are stored as their value: lower case, "-" for spaces (as Mobile Stock In makes them)</summary>
    public static string BrandValue(string label) => label.Trim().ToLowerInvariant().Replace(" ", "-");

    public static string Slug(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    /// <summary>Every company but the System Admin one (on start)</summary>
    public static async Task<int> SeedAllAsync(AppDbContext db)
    {
        var ids = await db.Tenants.Where(t => t.Email != SystemAdminEmail).Select(t => t.Id).ToListAsync();
        var added = 0;
        foreach (var id in ids) added += await SeedAsync(db, id);
        return added;
    }

    /// <summary>Adds what the company does not have yet (deleted ones count as had) and saves</summary>
    public static async Task<int> SeedAsync(AppDbContext db, int tenantId)
    {
        if (tenantId <= 0) return 0;
        var now = AppClock.UtcNow;
        var cats = (await db.Categories.IgnoreQueryFilters().Where(c => c.TenantId == tenantId).Select(c => new { c.Name, c.Slug }).ToListAsync())
            .SelectMany(c => new[] { c.Name.Trim().ToLowerInvariant(), c.Slug.Trim().ToLowerInvariant() }).ToHashSet();
        var brands = (await db.Brands.IgnoreQueryFilters().Where(b => b.TenantId == tenantId).Select(b => new { b.Value, b.Label }).ToListAsync())
            .SelectMany(b => new[] { BrandValue(b.Value), BrandValue(b.Label) }).ToHashSet();
        var units = (await db.Units.IgnoreQueryFilters().Where(u => u.TenantId == tenantId).Select(u => new { u.Value, u.Label }).ToListAsync())
            .SelectMany(u => new[] { u.Value.Trim().ToLowerInvariant(), u.Label.Trim().ToLowerInvariant() }).ToHashSet();

        var added = 0;
        foreach (var name in Categories)
            if (!cats.Contains(name.ToLowerInvariant()) && !cats.Contains(Slug(name)))
            {
                db.Categories.Add(new Category { TenantId = tenantId, Name = name, Slug = Slug(name), Status = "active", CreatedOn = now });
                added++;
            }
        foreach (var label in Brands)
            if (!brands.Contains(BrandValue(label)))
            {
                db.Brands.Add(new Brand { TenantId = tenantId, Value = BrandValue(label), Label = label, Status = "active", CreatedAt = now });
                added++;
            }
        foreach (var (value, label) in Units)
            if (!units.Contains(value) && !units.Contains(label.ToLowerInvariant()))
            {
                db.Units.Add(new Unit { TenantId = tenantId, Value = value, Label = label, Status = "active", CreatedAt = now });
                added++;
            }
        if (added > 0) await db.SaveChangesAsync();
        return added;
    }
}
