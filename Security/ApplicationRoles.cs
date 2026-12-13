namespace Library_Management_System.Security;

public static class ApplicationRoles
{
    public const string Admin = "Admin";
    public const string Librarian = "Librarian";
    public const string User = "User";

    public static IReadOnlyList<string> All { get; } =
        [Admin, Librarian, User];
}

public static class ApplicationPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string LibrarianOnly = "LibrarianOnly";
    public const string UserOnly = "UserOnly";
}
