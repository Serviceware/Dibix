-- @Name ETagMultiple
-- @Return ClrTypes:ETagMultipleContract Mode:Single
-- @Return ClrTypes:ETagMultipleItem Name:Items
-- @MergeGridResult
CREATE PROCEDURE [dbo].[dbx_tests_syntax_etag_multiple]
                       @id INT
  ,                    @ifnonematch NVARCHAR(50) = NULL
  , /* @NotModified */ @notmodified NVARCHAR(50) = NULL OUTPUT
  ,                    @itemcount INT OUTPUT
AS
BEGIN
	DECLARE @etag NVARCHAR(50) = N'2af35be0'

	SET @itemcount = 1
	SET @notmodified = IIF(@ifnonematch = @etag, @etag, NULL)

	IF @notmodified IS NOT NULL
		RETURN

	SELECT [id] = @id, [etag] = @etag, [name] = N'Name'
	SELECT [id] = 1, [name] = N'Item'
END