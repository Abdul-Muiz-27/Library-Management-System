using System.ComponentModel.DataAnnotations;

namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookCopyFormViewModel
{
    public int? BookCopyId { get; set; }
    public int BookId { get; set; }
    public string BookTitle { get; set; } = string.Empty;

    [Required, StringLength(50)]
    [Display(Name = "Accession number")]
    public string AccessionNumber { get; set; } = string.Empty;

    public string? CurrentStatus { get; set; }
    public DateTime? CreatedAtUtc { get; set; }
}
