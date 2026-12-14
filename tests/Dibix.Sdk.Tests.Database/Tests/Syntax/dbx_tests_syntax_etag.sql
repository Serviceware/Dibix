-- @Name ETag
-- @Return ClrTypes:ETagContract Mode:Single
CREATE PROCEDURE [dbo].[dbx_tests_syntax_etag]
                       @id INT
  ,                    @ifnonematch NVARCHAR(50) = NULL
  , /* @NotModified */ @notmodified NVARCHAR(50) = NULL OUTPUT
AS
BEGIN
	DECLARE @etag NVARCHAR(50) = N'2af35be0'

	SET @notmodified = IIF(@ifnonematch = @etag, @etag, NULL)

	IF @notmodified IS NOT NULL
		RETURN

	SELECT [id] = @id, [etag] = @etag, [name] = N'Name'
END