/*
    Library Management System - library schema only

    Prerequisite: ASP.NET Core Identity migrations have already created
    dbo.AspNetUsers in this database. This script intentionally does not
    create or modify Identity tables.

    Review this script before execution. It has not been executed.
*/

SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.AspNetUsers', N'U') IS NULL
    THROW 51000, 'dbo.AspNetUsers must exist before the library schema is created.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    CREATE TABLE dbo.Book
    (
        BookId           INT IDENTITY(1,1) NOT NULL,
        ISBN             NVARCHAR(20) NOT NULL,
        Title            NVARCHAR(300) NOT NULL,
        AuthorNames      NVARCHAR(1000) NULL,
        Category         NVARCHAR(100) NULL,
        Publisher        NVARCHAR(200) NULL,
        Subtitle         NVARCHAR(300) NULL,
        Edition          NVARCHAR(50) NULL,
        PublicationYear  SMALLINT NULL,
        Description      NVARCHAR(2000) NULL,
        Language         NVARCHAR(50) NULL,
        CurrentPrice     DECIMAL(28,2) NOT NULL,
        IsActive         BIT NOT NULL
            CONSTRAINT DF_Book_IsActive DEFAULT (1),

        CONSTRAINT PK_Book PRIMARY KEY CLUSTERED (BookId),
        CONSTRAINT UQ_Book_ISBN UNIQUE (ISBN),
        CONSTRAINT CK_Book_CurrentPrice_Positive CHECK (CurrentPrice > 0)
    );

    CREATE TABLE dbo.BookCopy
    (
        BookCopyId       INT IDENTITY(1,1) NOT NULL,
        BookId           INT NOT NULL,
        AccessionNumber  NVARCHAR(50) NOT NULL,
        Status           NVARCHAR(10) NOT NULL
            CONSTRAINT DF_BookCopy_Status DEFAULT (N'Available'),
        CreatedAtUtc     DATETIME2(7) NOT NULL
            CONSTRAINT DF_BookCopy_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
        RowVersion       ROWVERSION NOT NULL,

        CONSTRAINT PK_BookCopy PRIMARY KEY CLUSTERED (BookCopyId),
        CONSTRAINT UQ_BookCopy_AccessionNumber UNIQUE (AccessionNumber),
        CONSTRAINT CK_BookCopy_Status CHECK (Status IN (N'Available', N'Borrowed')),
        CONSTRAINT FK_BookCopy_Book FOREIGN KEY (BookId)
            REFERENCES dbo.Book (BookId) ON DELETE NO ACTION
    );

    CREATE TABLE dbo.Borrowing
    (
        BorrowingId          INT IDENTITY(1,1) NOT NULL,
        BorrowerUserId       NVARCHAR(450) NOT NULL,
        BookCopyId           INT NOT NULL,
        IssuedByUserId       NVARCHAR(450) NOT NULL,
        ReceivedByUserId     NVARCHAR(450) NULL,
        IssuedAtUtc          DATETIME2(7) NOT NULL,
        DueAtUtc             DATETIME2(7) NOT NULL,
        ReturnedAtUtc        DATETIME2(7) NULL,
        BookPriceSnapshot    DECIMAL(28,2) NOT NULL,
        FineRateSnapshot     DECIMAL(9,8) NOT NULL
            CONSTRAINT DF_Borrowing_FineRateSnapshot DEFAULT (0.00050000),
        Status               NVARCHAR(10) NOT NULL,
        RowVersion           ROWVERSION NOT NULL,

        CONSTRAINT PK_Borrowing PRIMARY KEY CLUSTERED (BorrowingId),
        CONSTRAINT CK_Borrowing_Status CHECK
        (
            (Status = N'Active'
                AND ReturnedAtUtc IS NULL
                AND ReceivedByUserId IS NULL)
            OR
            (Status = N'Returned'
                AND ReturnedAtUtc IS NOT NULL
                AND ReceivedByUserId IS NOT NULL)
        ),
        CONSTRAINT CK_Borrowing_DueAfterIssue CHECK (DueAtUtc > IssuedAtUtc),
        CONSTRAINT CK_Borrowing_DueExactly14Days CHECK
            (DueAtUtc = DATEADD(DAY, 14, IssuedAtUtc)),
        CONSTRAINT CK_Borrowing_ReturnAfterIssue CHECK
            (ReturnedAtUtc IS NULL OR ReturnedAtUtc >= IssuedAtUtc),
        CONSTRAINT CK_Borrowing_BookPriceSnapshot_Positive CHECK
            (BookPriceSnapshot > 0),
        CONSTRAINT CK_Borrowing_FineRateSnapshot_Positive CHECK
            (FineRateSnapshot > 0),
        CONSTRAINT FK_Borrowing_Borrower FOREIGN KEY (BorrowerUserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE NO ACTION,
        CONSTRAINT FK_Borrowing_BookCopy FOREIGN KEY (BookCopyId)
            REFERENCES dbo.BookCopy (BookCopyId) ON DELETE NO ACTION,
        CONSTRAINT FK_Borrowing_IssuedBy FOREIGN KEY (IssuedByUserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE NO ACTION,
        CONSTRAINT FK_Borrowing_ReceivedBy FOREIGN KEY (ReceivedByUserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE NO ACTION
    );

    CREATE TABLE dbo.Fine
    (
        FineId             INT IDENTITY(1,1) NOT NULL,
        BorrowerUserId     NVARCHAR(450) NOT NULL,
        BookCopyId         INT NOT NULL,
        OutstandingAmount  DECIMAL(28,2) NOT NULL,
        Status             NVARCHAR(10) NOT NULL,
        CreatedAtUtc       DATETIME2(7) NOT NULL
            CONSTRAINT DF_Fine_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
        UpdatedAtUtc       DATETIME2(7) NOT NULL
            CONSTRAINT DF_Fine_UpdatedAtUtc DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_Fine PRIMARY KEY CLUSTERED (FineId),
        CONSTRAINT UQ_Fine_Borrower_BookCopy UNIQUE (BorrowerUserId, BookCopyId),
        CONSTRAINT CK_Fine_Status_And_Balance CHECK
        (
            (Status = N'Unpaid' AND OutstandingAmount > 0)
            OR
            (Status = N'Paid' AND OutstandingAmount = 0)
        ),
        CONSTRAINT FK_Fine_Borrower FOREIGN KEY (BorrowerUserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE NO ACTION,
        CONSTRAINT FK_Fine_BookCopy FOREIGN KEY (BookCopyId)
            REFERENCES dbo.BookCopy (BookCopyId) ON DELETE NO ACTION
    );

    CREATE TABLE dbo.FineCharge
    (
        FineChargeId          INT IDENTITY(1,1) NOT NULL,
        FineId                INT NOT NULL,
        BorrowingId           INT NOT NULL,
        BookPriceSnapshot     DECIMAL(28,2) NOT NULL,
        FineRateSnapshot      DECIMAL(9,8) NOT NULL,
        CompletedOverdueHours BIGINT NOT NULL,
        ChargeAmount          DECIMAL(28,2) NOT NULL,
        CalculatedAtUtc       DATETIME2(7) NOT NULL,

        CONSTRAINT PK_FineCharge PRIMARY KEY CLUSTERED (FineChargeId),
        CONSTRAINT UQ_FineCharge_Borrowing UNIQUE (BorrowingId),
        CONSTRAINT CK_FineCharge_BookPriceSnapshot_Positive CHECK
            (BookPriceSnapshot > 0),
        CONSTRAINT CK_FineCharge_FineRateSnapshot_Positive CHECK
            (FineRateSnapshot > 0),
        CONSTRAINT CK_FineCharge_CompletedHours_Positive CHECK
            (CompletedOverdueHours > 0),
        CONSTRAINT CK_FineCharge_ChargeAmount_Positive CHECK
            (ChargeAmount > 0),
        CONSTRAINT FK_FineCharge_Fine FOREIGN KEY (FineId)
            REFERENCES dbo.Fine (FineId) ON DELETE NO ACTION,
        CONSTRAINT FK_FineCharge_Borrowing FOREIGN KEY (BorrowingId)
            REFERENCES dbo.Borrowing (BorrowingId) ON DELETE NO ACTION
    );

    CREATE TABLE dbo.AuditLog
    (
        AuditLogId         BIGINT IDENTITY(1,1) NOT NULL,
        ActorUserId        NVARCHAR(450) NULL,
        ActorNameSnapshot  NVARCHAR(256) NOT NULL,
        ActionType         NVARCHAR(50) NOT NULL,
        EntityName         NVARCHAR(128) NOT NULL,
        AffectedRecordId   NVARCHAR(100) NOT NULL,
        OccurredAtUtc      DATETIME2(7) NOT NULL
            CONSTRAINT DF_AuditLog_OccurredAtUtc DEFAULT (SYSUTCDATETIME()),
        DetailsJson        NVARCHAR(MAX) NULL,

        CONSTRAINT PK_AuditLog PRIMARY KEY CLUSTERED (AuditLogId),
        CONSTRAINT FK_AuditLog_Actor FOREIGN KEY (ActorUserId)
            REFERENCES dbo.AspNetUsers (Id) ON DELETE SET NULL
    );

    CREATE UNIQUE INDEX UX_Borrowing_OneActivePerCopy
        ON dbo.Borrowing (BookCopyId)
        WHERE Status = N'Active';

    CREATE INDEX IX_Book_Title
        ON dbo.Book (Title);

    CREATE INDEX IX_BookCopy_Book_Status
        ON dbo.BookCopy (BookId, Status);

    CREATE INDEX IX_Borrowing_Borrower_IssuedAt
        ON dbo.Borrowing (BorrowerUserId, IssuedAtUtc);

    CREATE INDEX IX_Borrowing_Active_Borrower
        ON dbo.Borrowing (BorrowerUserId)
        WHERE Status = N'Active';

    CREATE INDEX IX_Borrowing_Active_DueAt
        ON dbo.Borrowing (DueAtUtc)
        WHERE Status = N'Active';

    CREATE INDEX IX_Fine_Borrower_Status
        ON dbo.Fine (BorrowerUserId, Status);

    CREATE INDEX IX_FineCharge_Fine_CalculatedAt
        ON dbo.FineCharge (FineId, CalculatedAtUtc);

    CREATE INDEX IX_AuditLog_Entity_Record_OccurredAt
        ON dbo.AuditLog (EntityName, AffectedRecordId, OccurredAtUtc);

    CREATE INDEX IX_AuditLog_Actor_OccurredAt
        ON dbo.AuditLog (ActorUserId, OccurredAtUtc);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;
