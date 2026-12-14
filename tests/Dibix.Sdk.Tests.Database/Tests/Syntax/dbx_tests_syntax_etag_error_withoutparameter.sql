-- @Name ETagErrorWithoutParameter
-- @Return ClrTypes:ETagContractWithoutParameter Mode:Single
CREATE PROCEDURE [dbo].[dbx_tests_syntax_etag_error_withoutparameter] @id INT
AS
BEGIN
	SELECT [id] = @id, [etag] = N'1'
END