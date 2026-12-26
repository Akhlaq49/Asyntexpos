namespace ReactPosApi.DTOs;

/// <summary>One inventory product on Inventory > Website Products: whether the public website lists it and its price</summary>
public class WebsiteProductDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Sku { get; set; }
    public string? Brand { get; set; }
    public string? Category { get; set; }
    public bool IsPhone { get; set; }
    public decimal Price { get; set; }
    /// <summary>Phones: units in stock; other items: quantity</summary>
    public int InStock { get; set; }
    public string? Image { get; set; }
    public bool ShowOnWebsite { get; set; }
    public bool ShowPrice { get; set; }
    /// <summary>The website sells iPhones and accessories only: false for other phones (never listed)</summary>
    public bool Sellable { get; set; }
}

/// <summary>Change what the website shows for one or more products (a value left null is not changed)</summary>
public class UpdateWebsiteProductsDto
{
    public List<int> ProductIds { get; set; } = new();
    public bool? ShowOnWebsite { get; set; }
    public bool? ShowPrice { get; set; }
}
