-- @Name ETagError
-- @Return ClrTypes:ETagContractError Mode:Single
-- @Unbuffered
CREATE PROCEDURE [dbo].[dbx_tests_syntax_etag_error]
                       @id INT
  ,                    @ifnonematch NVARCHAR(50) = NULL
  , /* @NotModified */ @notmodified INT = NULL OUTPUT
  , /* @NotModified */ @notmodifiedagain NVARCHAR(50) = NULL OUTPUT
AS
BEGIN
	SET @notmodified = IIF(@ifnonematch IS NOT NULL, 1, NULL)
	SET @notmodifiedagain = @ifnonematch

	IF @notmodified IS NOT NULL
		RETURN

	SELECT [id] = @id, [version] = CONVERT(BINARY(8), @id), [name] = N'Name'
END