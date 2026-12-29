using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

/// <summary>
/// Pictures of iPhone models (INVT_MIMG). Every iPhone released up to the iPhone 18 Pro and the iPhone Duo has one; a
/// phone received by Mobile Stock In whose product has no picture gets its model's, so the POS product list and the
/// website show it. The pictures are real photos of the back of each model from Wikimedia Commons (CC BY-SA 4.0, CC BY 4.0
/// or CC0, credit in Source/Author), cut out and straightened, kept in the POS frontend at public/iphone-catalog. The
/// iPhone Duo is still a drawing: there is no photo of it.
/// ImagePath on the product is the frontend address (ProductCatalog:ImageBaseUrl) + the picture's path.
/// </summary>
public static class PhoneImageCatalog
{
    public const string License = "CC BY-SA 4.0";
    public const string Folder = "/iphone-catalog/";

    public sealed record Entry(string ModelName, string Image, string Source, string Author, string License = License);

    /// <summary>Every model, newest last; models that share a design share a picture</summary>
    public static readonly Entry[] Models =
    {
        new("iPhone X", "iphone-x", "https://commons.wikimedia.org/wiki/File:Apple_iPhone_X_-_back_(8111).jpg", "Gregory Varnum"),
        new("iPhone XS", "iphone-xs", "https://commons.wikimedia.org/wiki/File:Apple_iPhone_X_-_back_(8111).jpg", "Gregory Varnum"),
        new("iPhone XS Max", "iphone-xs", "https://commons.wikimedia.org/wiki/File:Apple_iPhone_X_-_back_(8111).jpg", "Gregory Varnum"),
        new("iPhone XR", "iphone-xr", "https://commons.wikimedia.org/wiki/File:IPhone_XR_Coral.jpg", "茅野ふたば"),
        new("iPhone 11", "iphone-11", "https://commons.wikimedia.org/wiki/File:IPhone_11_Product_RED.jpg", "IToms"),
        new("iPhone 11 Pro", "iphone-11-pro", "https://commons.wikimedia.org/wiki/File:Scan_of_back_of_iPhone_11_Pro_Max_Space_Grey.jpg", "Dllu"),
        new("iPhone 11 Pro Max", "iphone-11-pro", "https://commons.wikimedia.org/wiki/File:Scan_of_back_of_iPhone_11_Pro_Max_Space_Grey.jpg", "Dllu"),
        new("iPhone SE", "iphone-se", "https://commons.wikimedia.org/wiki/File:IPhone_SE_(2020)_Product_Red.jpg", "Seth Whales"),
        new("iPhone 12 mini", "iphone-12", "https://commons.wikimedia.org/wiki/File:IPhone_12_Mini_-_6.jpg", "KKPCW（Kyu3）"),
        new("iPhone 12", "iphone-12", "https://commons.wikimedia.org/wiki/File:IPhone_12_Mini_-_6.jpg", "KKPCW（Kyu3）"),
        new("iPhone 12 Pro", "iphone-12-pro", "https://commons.wikimedia.org/wiki/File:IPhone_12_Pro_backside.jpg", "茅野ふたば"),
        new("iPhone 12 Pro Max", "iphone-12-pro", "https://commons.wikimedia.org/wiki/File:IPhone_12_Pro_backside.jpg", "茅野ふたば"),
        new("iPhone 13 mini", "iphone-13", "https://commons.wikimedia.org/wiki/File:IPhone_13_iPhone_4s_backside_01.jpg", "CGBR"),
        new("iPhone 13", "iphone-13", "https://commons.wikimedia.org/wiki/File:IPhone_13_iPhone_4s_backside_01.jpg", "CGBR"),
        new("iPhone 13 Pro", "iphone-13-pro", "https://commons.wikimedia.org/wiki/File:IPhone_13_Pro_20260925_Sierrablau.jpg", "NutzerAusBerlin", "CC0"),
        new("iPhone 13 Pro Max", "iphone-13-pro", "https://commons.wikimedia.org/wiki/File:IPhone_13_Pro_20260925_Sierrablau.jpg", "NutzerAusBerlin", "CC0"),
        new("iPhone 14", "iphone-14", "https://commons.wikimedia.org/wiki/File:IPhone_13_and_iPhone_14_Plus.jpg", "Kskhh"),
        new("iPhone 14 Plus", "iphone-14", "https://commons.wikimedia.org/wiki/File:IPhone_13_and_iPhone_14_Plus.jpg", "Kskhh"),
        new("iPhone 14 Pro", "iphone-14-pro", "https://commons.wikimedia.org/wiki/File:IPhone_14_Pro_Max_Deep_purple_A2896_China,_Hong_Kong_and_Macao_version_rear.jpg", "茅野ふたば"),
        new("iPhone 14 Pro Max", "iphone-14-pro", "https://commons.wikimedia.org/wiki/File:IPhone_14_Pro_Max_Deep_purple_A2896_China,_Hong_Kong_and_Macao_version_rear.jpg", "茅野ふたば"),
        new("iPhone 15", "iphone-15", "https://commons.wikimedia.org/wiki/File:Back_of_iPhone_15.jpg", "ThePhotoGraphIc"),
        new("iPhone 15 Plus", "iphone-15", "https://commons.wikimedia.org/wiki/File:Back_of_iPhone_15.jpg", "ThePhotoGraphIc"),
        new("iPhone 15 Pro", "iphone-15-pro", "https://commons.wikimedia.org/wiki/File:IPhone_15_pro_max.png", "Ka Kit Pang"),
        new("iPhone 15 Pro Max", "iphone-15-pro", "https://commons.wikimedia.org/wiki/File:IPhone_15_pro_max.png", "Ka Kit Pang"),
        new("iPhone 16", "iphone-16", "https://commons.wikimedia.org/wiki/File:IPhone_16_Ultramarine_Rear.png", "Padgriffin", "CC BY 4.0"),
        new("iPhone 16 Plus", "iphone-16", "https://commons.wikimedia.org/wiki/File:IPhone_16_Ultramarine_Rear.png", "Padgriffin", "CC BY 4.0"),
        new("iPhone 16 Pro", "iphone-16-pro", "https://commons.wikimedia.org/wiki/File:IPhone_16_Pro_-_black.jpg", "Farragutful"),
        new("iPhone 16 Pro Max", "iphone-16-pro", "https://commons.wikimedia.org/wiki/File:IPhone_16_Pro_-_black.jpg", "Farragutful"),
        new("iPhone 16e", "iphone-16e", "https://commons.wikimedia.org/wiki/File:IPhone_16e_black_rear_view.jpg", "茅野ふたば"),
        new("iPhone 17", "iphone-17", "https://commons.wikimedia.org/wiki/File:IPhone_17_backside_(Lavender)_(Oct_1,_2025).jpg", "茅野ふたば"),
        new("iPhone Air", "iphone-air", "https://commons.wikimedia.org/wiki/File:IPhone_Air_(Cloud_White)_-_Backside.jpg", "AzureSaturn", "CC0"),
        new("iPhone 17 Pro", "iphone-17-pro", "https://commons.wikimedia.org/wiki/File:IPhone_17_Pro_Max_(Cosmic_Orange)_-_Backside.jpg", "AzureSaturn", "CC0"),
        new("iPhone 17 Pro Max", "iphone-17-pro", "https://commons.wikimedia.org/wiki/File:IPhone_17_Pro_Max_(Cosmic_Orange)_-_Backside.jpg", "AzureSaturn", "CC0"),
        new("iPhone 17e", "iphone-17e", "https://commons.wikimedia.org/wiki/File:IPhone_17e_backside.jpg", "茅野ふたば"),
        new("iPhone 18 Pro", "iphone-18-pro", "https://commons.wikimedia.org/wiki/File:IPhone_18_Pro_Max_rear.jpg", "茅野ふたば"),
        new("iPhone 18 Pro Max", "iphone-18-pro", "https://commons.wikimedia.org/wiki/File:IPhone_18_Pro_Max_rear.jpg", "茅野ふたば"),
        new("iPhone Duo", "iphone-duo", "https://commons.wikimedia.org/wiki/File:IPhone_Duo_Folded_Vector.svg", "Rafael Fernandez"),
    };

    /// <summary>Apple's identifiers (what the phone reports when the reader doesn't know its name) → name</summary>
    private static readonly Dictionary<string, string> Identifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["iPhone10,3"] = "iPhone X", ["iPhone10,6"] = "iPhone X", ["iPhone11,2"] = "iPhone XS", ["iPhone11,4"] = "iPhone XS Max",
        ["iPhone11,6"] = "iPhone XS Max", ["iPhone11,8"] = "iPhone XR", ["iPhone12,1"] = "iPhone 11", ["iPhone12,3"] = "iPhone 11 Pro",
        ["iPhone12,5"] = "iPhone 11 Pro Max", ["iPhone12,8"] = "iPhone SE", ["iPhone14,6"] = "iPhone SE",
        ["iPhone13,1"] = "iPhone 12 mini", ["iPhone13,2"] = "iPhone 12", ["iPhone13,3"] = "iPhone 12 Pro", ["iPhone13,4"] = "iPhone 12 Pro Max",
        ["iPhone14,4"] = "iPhone 13 mini", ["iPhone14,5"] = "iPhone 13", ["iPhone14,2"] = "iPhone 13 Pro", ["iPhone14,3"] = "iPhone 13 Pro Max",
        ["iPhone14,7"] = "iPhone 14", ["iPhone14,8"] = "iPhone 14 Plus", ["iPhone15,2"] = "iPhone 14 Pro", ["iPhone15,3"] = "iPhone 14 Pro Max",
        ["iPhone15,4"] = "iPhone 15", ["iPhone15,5"] = "iPhone 15 Plus", ["iPhone16,1"] = "iPhone 15 Pro", ["iPhone16,2"] = "iPhone 15 Pro Max",
        ["iPhone17,3"] = "iPhone 16", ["iPhone17,4"] = "iPhone 16 Plus", ["iPhone17,1"] = "iPhone 16 Pro", ["iPhone17,2"] = "iPhone 16 Pro Max",
        ["iPhone17,5"] = "iPhone 16e",
        ["iPhone18,3"] = "iPhone 17", ["iPhone18,1"] = "iPhone 17 Pro", ["iPhone18,2"] = "iPhone 17 Pro Max", ["iPhone18,4"] = "iPhone Air",
        ["iPhone18,5"] = "iPhone 17e",
    };

    private static readonly Regex ModelPattern = new(
        @"iphone\s*(?<gen>\d{1,2}e?|xs|xr|x|se|air|duo|fold)\b(?:\s*\(\w+ generation\))?\s*(?<v>pro\s*max|pro|plus|max|mini)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The key a product is matched on ("iphone 13 pro max"), read from its model or name; null if not an iPhone</summary>
    public static string? KeyFor(string? model, string? name)
    {
        foreach (var text in new[] { model, name })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var t = text;
            var id = Regex.Match(t, @"iPhone\d+,\d+", RegexOptions.IgnoreCase);
            if (id.Success && Identifiers.TryGetValue(id.Value, out var known)) t = known;
            var m = ModelPattern.Match(t);
            if (!m.Success) continue;
            var gen = m.Groups["gen"].Value.ToLowerInvariant();
            if (gen == "fold") gen = "duo";
            var v = Regex.Replace(m.Groups["v"].Value.ToLowerInvariant(), @"\s+", " ");
            if (v == "max" && gen != "xs") v = "pro max";
            return Key(v.Length > 0 ? $"iphone {gen} {v}" : $"iphone {gen}");
        }
        return null;
    }

    public static string Key(string modelName) => Regex.Replace(modelName.Trim().ToLowerInvariant(), @"\s+", " ");

    /// <summary>Writes the catalog into INVT_MIMG (on start): new models are added, changed ones updated</summary>
    public static async Task SeedAsync(AppDbContext db)
    {
        var rows = await db.PhoneModelImages.ToListAsync();
        foreach (var e in Models)
        {
            var key = Key(e.ModelName);
            var row = rows.FirstOrDefault(r => r.ModelKey == key);
            if (row == null) db.PhoneModelImages.Add(row = new PhoneModelImage { ModelKey = key });
            row.Brand = "Apple";
            row.ModelName = e.ModelName;
            row.ImagePath = Folder + e.Image + ".png";
            row.Source = e.Source;
            row.License = e.License;
            row.Author = e.Author;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Gives each of these phone products that has no picture its model's picture (saved by the caller).
    /// baseUrl: the POS frontend's address, where the pictures are.
    /// </summary>
    public static async Task<int> AttachAsync(AppDbContext db, IEnumerable<Product> products, string? baseUrl)
    {
        var phones = products.Where(p => p.IsMobileDevice && p.Id > 0).ToList();
        if (phones.Count == 0) return 0;
        var ids = phones.Select(p => p.Id).ToList();
        var withPictures = (await db.ProductImages.IgnoreQueryFilters().NotDeleted().Where(i => ids.Contains(i.ProductId)).Select(i => i.ProductId).ToListAsync()).ToHashSet();
        var pending = db.ChangeTracker.Entries<ProductImage>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.ProductId).ToHashSet();
        var catalog = await db.PhoneModelImages.ToDictionaryAsync(r => r.ModelKey, r => r.ImagePath);
        var added = 0;
        foreach (var p in phones)
        {
            if (withPictures.Contains(p.Id) || pending.Contains(p.Id)) continue;
            var key = KeyFor(p.Model, p.ProductName);
            if (key == null || !catalog.TryGetValue(key, out var path)) continue;
            db.ProductImages.Add(new ProductImage { TenantId = p.TenantId, ProductId = p.Id, ImagePath = Address(baseUrl, path), CreatedAt = DateTime.UtcNow });
            added++;
        }
        return added;
    }

    /// <summary>Every company's iPhone products without a picture get one (on start: phones received before this existed)</summary>
    public static async Task<int> BackfillAsync(AppDbContext db, string? baseUrl)
    {
        var phones = await db.Products.IgnoreQueryFilters().NotDeleted().Where(p => p.IsMobileDevice).ToListAsync();
        var added = await AttachAsync(db, phones, baseUrl);
        if (added > 0) await db.SaveChangesAsync();
        return added;
    }

    public static string Address(string? baseUrl, string path) =>
        string.IsNullOrWhiteSpace(baseUrl) ? path : baseUrl.TrimEnd('/') + path;
}
