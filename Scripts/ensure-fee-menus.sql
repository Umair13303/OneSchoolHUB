-- Ensure Fees submenu items used by the fee UI (safe to re-run).
-- Adds / activates: Student Discounts, Print Challan
-- Roles: SuperAdmin (1), Admin (2), Principal (3)

SET NOCOUNT ON;

DECLARE @FeesParent INT = (
    SELECT TOP 1 MenuItemId
    FROM dbo.MenuItems
    WHERE ParentId IS NULL AND Title = N'Fees'
    ORDER BY CASE WHEN IsDeleted = 0 THEN 0 ELSE 1 END, MenuItemId
);

IF @FeesParent IS NULL
BEGIN
    RAISERROR(N'Fees parent menu not found.', 16, 1);
    RETURN;
END

-- Keep Fees group itself visible for the roles that need fee screens.
UPDATE dbo.MenuItems
SET IsActive = 1, IsDeleted = 0
WHERE MenuItemId = @FeesParent;

IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 1)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 1);
IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 2)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 2);
IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 3)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 3);

-- ── Student Discounts ───────────────────────────────────────────────────────
IF EXISTS (SELECT 1 FROM dbo.MenuItems WHERE RouteUrl = N'/fees/student-discounts')
BEGIN
    UPDATE dbo.MenuItems
    SET ParentId = @FeesParent,
        Title = N'Student Discounts',
        Icon = N'confirmation_number',
        SortOrder = 77,
        IsActive = 1,
        IsDeleted = 0
    WHERE RouteUrl = N'/fees/student-discounts';
END
ELSE
BEGIN
    INSERT INTO dbo.MenuItems
        (ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt)
    VALUES
        (@FeesParent, N'Student Discounts', N'confirmation_number', N'/fees/student-discounts', 77, 1, 0, SYSUTCDATETIME());
END

DECLARE @SdMenu INT = (
    SELECT TOP 1 MenuItemId
    FROM dbo.MenuItems
    WHERE RouteUrl = N'/fees/student-discounts' AND IsDeleted = 0
    ORDER BY MenuItemId
);

IF @SdMenu IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 1)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 2)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 2);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 3)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 3);
END

-- ── Print Challan ───────────────────────────────────────────────────────────
IF EXISTS (SELECT 1 FROM dbo.MenuItems WHERE RouteUrl = N'/fees/challan-print')
BEGIN
    UPDATE dbo.MenuItems
    SET ParentId = @FeesParent,
        Title = N'Print Challan',
        Icon = N'print',
        SortOrder = 80,
        IsActive = 1,
        IsDeleted = 0
    WHERE RouteUrl = N'/fees/challan-print';
END
ELSE
BEGIN
    INSERT INTO dbo.MenuItems
        (ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt)
    VALUES
        (@FeesParent, N'Print Challan', N'print', N'/fees/challan-print', 80, 1, 0, SYSUTCDATETIME());
END

DECLARE @PrintMenu INT = (
    SELECT TOP 1 MenuItemId
    FROM dbo.MenuItems
    WHERE RouteUrl = N'/fees/challan-print' AND IsDeleted = 0
    ORDER BY MenuItemId
);

IF @PrintMenu IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 1)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 2)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 2);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 3)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 3);
END

SELECT MenuItemId, Title, RouteUrl, SortOrder, IsActive, IsDeleted
FROM dbo.MenuItems
WHERE RouteUrl IN (N'/fees/student-discounts', N'/fees/challan-print')
ORDER BY SortOrder, MenuItemId;
