using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

/// <summary>
/// Pictures of iPhones. A phone received by Mobile Stock In whose product has no picture gets the photo of its model in
/// its colour (Colors), so the POS product list and the website show the phone as it is. A colour with no photo gets
/// none: a photo in another colour would be wrong. The photos are real photos of the back from Wikimedia Commons
/// (CC BY-SA 4.0, CC BY 4.0 or CC0, credit in Source/Author), cut out, kept in the POS frontend at public/iphone-catalog
/// ("iphone-17--sage.webp": the model's design, then the colour).
/// Models (INVT_MIMG) are the designs: models that look the same share one (iPhone 13 mini and 13).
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

    public sealed record ColorPhoto(string Image, string Source, string Author, string License = License);

    /// <summary>The photos: "design--colour", the colour as Slug gives it</summary>
    public static readonly ColorPhoto[] Colors =
    {
        new("iphone-11--product-red", "https://commons.wikimedia.org/wiki/File:IPhone_11_Product_RED.jpg", "IToms"),
        new("iphone-11-pro--space-gray", "https://commons.wikimedia.org/wiki/File:Scan_of_back_of_iPhone_11_Pro_Max_Space_Grey.jpg", "Dllu"),
        new("iphone-12--black", "https://commons.wikimedia.org/wiki/File:IPhone_12_Mini_-_6.jpg", "KKPCW（Kyu3）"),
        new("iphone-13--product-red", "https://commons.wikimedia.org/wiki/File:IPhone_13_iPhone_4s_backside_01.jpg", "CGBR"),
        new("iphone-13-pro--sierra-blue", "https://commons.wikimedia.org/wiki/File:IPhone_13_Pro_20260925_Sierrablau.jpg", "NutzerAusBerlin", "CC0"),
        new("iphone-14--blue", "https://commons.wikimedia.org/wiki/File:A_blue_iPhone_14_Plus.jpg", "Kskhh"),
        new("iphone-14--yellow", "https://commons.wikimedia.org/wiki/File:IPhone_14_Plus_yellow.jpg", "茅野ふたば"),
        new("iphone-14-pro--deep-purple", "https://commons.wikimedia.org/wiki/File:IPhone_14_Pro_Max_Deep_purple_A2896_China,_Hong_Kong_and_Macao_version_rear.jpg", "茅野ふたば"),
        new("iphone-15--black", "https://commons.wikimedia.org/wiki/File:Back_of_iPhone_15.jpg", "ThePhotoGraphIc"),
        new("iphone-15--blue", "https://commons.wikimedia.org/wiki/File:Back_view_of_iPhone_15_Blue.jpg", "メイド理世"),
        new("iphone-15--pink", "https://commons.wikimedia.org/wiki/File:IPhone_15_pink.jpg", "茅野ふたば"),
        new("iphone-15-pro--natural-titanium", "https://commons.wikimedia.org/wiki/File:Back_view_of_iPhone_15_Pro_Max_Natural_Titanium.jpg", "メイド理世"),
        new("iphone-16--black", "https://commons.wikimedia.org/wiki/File:Back_view_of_iPhone_16_Plus_Black.jpg", "メイド理世"),
        new("iphone-16--pink", "https://commons.wikimedia.org/wiki/File:Back_view_of_iPhone_16_Plus_in_Pink.jpg", "メイド理世"),
        new("iphone-16--ultramarine", "https://commons.wikimedia.org/wiki/File:IPhone_16_Ultramarine_Rear.png", "Padgriffin", "CC BY 4.0"),
        new("iphone-16-pro--black-titanium", "https://commons.wikimedia.org/wiki/File:IPhone_16_Pro_-_black.jpg", "Farragutful"),
        new("iphone-16-pro--natural-titanium", "https://commons.wikimedia.org/wiki/File:Back_view_of_iPhone_16_Pro_Max_Natural_Titanium.jpg", "メイド理世"),
        new("iphone-16e--black", "https://commons.wikimedia.org/wiki/File:IPhone_16e_black_rear_view.jpg", "茅野ふたば"),
        new("iphone-17--black", "https://commons.wikimedia.org/wiki/File:Black_iPhone_17.jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17--lavender", "https://commons.wikimedia.org/wiki/File:Lavender_iPhone_17_(cropped).jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17--sage", "https://commons.wikimedia.org/wiki/File:Sage_iPhone_17_(cropped).jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17--white", "https://commons.wikimedia.org/wiki/File:White_iPhone_17_(cropped).jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17-pro--cosmic-orange", "https://commons.wikimedia.org/wiki/File:IPhone_17_Pro_Max_(Cosmic_Orange)_-_Backside.jpg", "AzureSaturn", "CC0"),
        new("iphone-17-pro--deep-blue", "https://commons.wikimedia.org/wiki/File:Deep_Blue_iPhone_17_Pro_Max_(cropped).jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17-pro--silver", "https://commons.wikimedia.org/wiki/File:Silver_iPhone_17_Pro_Max.jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-17e--soft-pink", "https://commons.wikimedia.org/wiki/File:IPhone_17e_backside.jpg", "茅野ふたば"),
        new("iphone-18-pro--burgundy", "https://commons.wikimedia.org/wiki/File:IPhone_18_Pro_Max_rear.jpg", "茅野ふたば"),
        new("iphone-air--cloud-white", "https://commons.wikimedia.org/wiki/File:IPhone_Air_(Cloud_White)_-_Backside.jpg", "AzureSaturn", "CC0"),
        new("iphone-air--light-gold", "https://commons.wikimedia.org/wiki/File:Light_Gold_iPhone_Air.jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-air--space-black", "https://commons.wikimedia.org/wiki/File:Space_Black_iPhone_Air.jpg", "Ahmad Ali Karim", "CC0"),
        new("iphone-se--product-red", "https://commons.wikimedia.org/wiki/File:IPhone_SE_(2020)_Product_Red.jpg", "Seth Whales"),
        new("iphone-se--starlight", "https://commons.wikimedia.org/wiki/File:IPhone_SE_3_Starlight_back,_27_May_2024.jpg", "メイド理世"),
        new("iphone-x--space-gray", "https://commons.wikimedia.org/wiki/File:Apple_iPhone_X_-_back_(8111).jpg", "Gregory Varnum"),
        new("iphone-xr--coral", "https://commons.wikimedia.org/wiki/File:IPhone_XR_Coral.jpg", "茅野ふたば"),
        new("iphone-xs--space-gray", "https://commons.wikimedia.org/wiki/File:Apple_iPhone_X_-_back_(8111).jpg", "Gregory Varnum"),
    };

    private static readonly Dictionary<string, ColorPhoto> ColorsByImage = Colors.ToDictionary(c => c.Image, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> DesignByKey = Models.ToDictionary(m => Key(m.ModelName), m => m.Image);

    /// <summary>Apple's colour name as a file name: "(PRODUCT)RED" → "product-red", "Space Grey" → "space-gray"</summary>
    public static string Slug(string color)
    {
        var c = color.Trim().ToLowerInvariant().Replace("grey", "gray");
        if (Regex.IsMatch(c, @"^\(?product\)?\s*red$|^red$")) return "product-red";
        return Regex.Replace(c, "[^a-z0-9]+", "-").Trim('-');
    }

    /// <summary>The photo of the iPhone in this colour ("/iphone-catalog/iphone-17--sage.webp"), or null when there is none</summary>
    public static string? PhotoFor(string? model, string? name, string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var key = KeyFor(model, name);
        if (key == null || !DesignByKey.TryGetValue(key, out var design)) return null;
        var slug = Slug(color);
        // "Natural" is the Natural Titanium of a Pro
        foreach (var s in new[] { slug, slug + "-titanium" })
            if (ColorsByImage.ContainsKey($"{design}--{s}")) return $"{Folder}{design}--{s}.webp";
        return null;
    }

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
    /// Gives each of these phone products that has no picture the photo of its model in the colour of one of its phones
    /// (saved by the caller). colors: the colours of the phones received, by product. baseUrl: the POS frontend's address.
    /// </summary>
    public static async Task<int> AttachAsync(AppDbContext db, IEnumerable<(Product Product, string? Color)> phones, string? baseUrl)
    {
        var list = phones.Where(x => x.Product.IsMobileDevice && x.Product.Id > 0).ToList();
        if (list.Count == 0) return 0;
        var ids = list.Select(x => x.Product.Id).Distinct().ToList();
        var withPictures = (await db.ProductImages.IgnoreQueryFilters().NotDeleted().Where(i => ids.Contains(i.ProductId)).Select(i => i.ProductId).ToListAsync()).ToHashSet();
        withPictures.UnionWith(db.ChangeTracker.Entries<ProductImage>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.ProductId));
        var added = 0;
        foreach (var (p, color) in list)
        {
            if (withPictures.Contains(p.Id)) continue;
            var path = PhotoFor(p.Model, p.ProductName, color ?? p.Color);
            if (path == null) continue;
            db.ProductImages.Add(new ProductImage { TenantId = p.TenantId, ProductId = p.Id, ImagePath = Address(baseUrl, path), CreatedAt = AppClock.UtcNow });
            withPictures.Add(p.Id);
            added++;
        }
        return added;
    }

    /// <summary>
    /// On start, for every company: the pictures this catalog gave before it knew colours (one per model, often in another
    /// colour than the phones) are taken away, and iPhone products without a picture get the photo of their phones'
    /// colour: in stock first, oldest first. A picture the shop added itself is never touched.
    /// </summary>
    public static async Task<int> BackfillAsync(AppDbContext db, string? baseUrl)
    {
        var modelPictures = Models.Select(m => Folder + m.Image + ".png").Distinct().ToList();
        var old = (await db.ProductImages.IgnoreQueryFilters().NotDeleted().Where(i => i.ImagePath.Contains(Folder)).ToListAsync())
            .Where(i => modelPictures.Any(m => i.ImagePath.EndsWith(m, StringComparison.OrdinalIgnoreCase))).ToList();
        if (old.Count > 0)
        {
            db.ProductImages.RemoveRange(old);   // soft delete (Data/SoftDelete.cs)
            await db.SaveChangesAsync();
        }

        var phones = await db.Products.IgnoreQueryFilters().NotDeleted().Where(p => p.IsMobileDevice).ToListAsync();
        var ids = phones.Select(p => p.Id).ToList();
        var units = await db.DeviceUnits.IgnoreQueryFilters().NotDeleted()
            .Where(u => ids.Contains(u.ProductId) && u.Color != null && u.Color != "")
            .Select(u => new { u.ProductId, u.Color, InStock = u.Status == DeviceUnitStatus.InStock, u.ReceivedAt })
            .ToListAsync();
        var pairs = phones.SelectMany(p => units.Where(u => u.ProductId == p.Id)
                .OrderByDescending(u => u.InStock).ThenBy(u => u.ReceivedAt)
                .Select(u => (p, (string?)u.Color))
                .DefaultIfEmpty((p, p.Color)))
            .ToList();
        var added = await AttachAsync(db, pairs, baseUrl);
        if (added > 0) await db.SaveChangesAsync();
        return added;
    }

    public static string Address(string? baseUrl, string path) =>
        string.IsNullOrWhiteSpace(baseUrl) ? path : baseUrl.TrimEnd('/') + path;
}
