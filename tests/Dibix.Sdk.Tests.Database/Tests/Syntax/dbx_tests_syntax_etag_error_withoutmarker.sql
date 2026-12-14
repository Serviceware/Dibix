-- @Name ETagErrorWithoutMarker
-- @Return ClrTypes:ETagContractWithoutMarker Mode:Single
CREATE PROCEDURE [dbo].[dbx_tests_syntax_etag_error_withoutmarker]
                       @id INT
  ,                    @ifnonematch NVARCHAR(50) = NULL
  , /* @NotModified */ @notmodified NVARCHAR(50) = NULL OUTPUT
AS
BEGIN
	SET @notmodified = @ifnonematch

	IF @notmodified IS NOT NULL
		RETURN

	SELECT [id] = @id, [etag] = N'1'
END