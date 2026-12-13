using System.ComponentModel.DataAnnotations;

namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookFormViewModel
{
    public int? BookId { get; set; }

    [Required, StringLength(20)]
    public string ISBN { get; set; } = string.Empty;

    [Required, StringLength(300)]
    public string Title { get; set; } = string.Empty;

    [StringLength(1000)]
    [Display(Name = "Author names")]
    public string? AuthorNames { get; set; }

    [StringLength(100)]
    public string? Category { get; set; }

    [StringLength(200)]
    public string? Publisher { get; set; }

    [StringLength(300)]
    public string? Subtitle { get; set; }

    [StringLength(50)]
    public string? Edition { get; set; }

    [Display(Name = "Publication year")]
    public short? PublicationYear { get; set; }

    [StringLength(2000)]
    public string? Description { get; set; }

    [StringLength(50)]
    public string? Language { get; set; }

    [Required]
    [Display(Name = "Current price")]
    public decimal CurrentPrice { get; set; }
}
