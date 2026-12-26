using System.ComponentModel.DataAnnotations;

namespace ReactPosApi.Models;

/// <summary>
/// The picture of a phone model (INVT_MIMG), shared by every company: when a phone of the model is received by Mobile
/// Stock In and its product has no picture, this one is attached to it (Services/INVT/PhoneImageCatalog.cs).
/// The rows are written on start from PhoneImageCatalog.Models; the pictures are in the POS frontend
/// (public/iphone-catalog), so ImagePath is a path on the frontend.
/// </summary>
public class PhoneModelImage
{
    [Key]
    public int Id { get; set; }

    [Required, MaxLength(50)]
    public string Brand { get; set; } = string.Empty;

    /// <summary>"iPhone 13 Pro Max"</summary>
    [Required, MaxLength(100)]
    public string ModelName { get; set; } = string.Empty;

    /// <summary>What a product's model is matched on: "iphone 13 pro max"</summary>
    [Required, MaxLength(100)]
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>"/iphone-catalog/iphone-13-pro.png": on the POS frontend</summary>
    [Required, MaxLength(300)]
    public string ImagePath { get; set; } = string.Empty;

    /// <summary>Where the picture came from, its licence and author (CC BY-SA asks for credit)</summary>
    [MaxLength(300)]
    public string? Source { get; set; }

    [MaxLength(50)]
    public string? License { get; set; }

    [MaxLength(150)]
    public string? Author { get; set; }
}
