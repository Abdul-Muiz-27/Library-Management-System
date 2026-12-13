namespace Library_Management_System.ViewModels.Librarian;

public sealed class BookStatusConfirmationViewModel
{
    public int BookId { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool Activate { get; set; }
}
