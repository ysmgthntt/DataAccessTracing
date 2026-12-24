namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DetectsUpdateAndDeleteWithoutWhere()
        {
            AssertMissingWhereClause(
                "UPDATE T SET A = 1",
                "update t set a = 1",
                "UPDATE T SET A = NULL",
                "DELETE FROM T",
                "DELETE T",
                "DELETE FROM T;",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1)",
                "DELETE FROM T RETURNING A",
                "UPDATE TOP (10) T SET A = 1",
                "WITH X AS (SELECT A FROM U WHERE B = 1) DELETE FROM T",
                "SELECT A FROM T WHERE B = 1; DELETE FROM T",
                "DELETE FROM T WHERE A = 1; UPDATE T SET A = 1");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithoutJoinCondition()
        {
            // 結合条件のない結合は、すべての行が対象になる。
            AssertMissingWhereClause(
                "DELETE FROM T USING U",
                "UPDATE T SET A = U.A FROM U",
                "UPDATE T SET A = 1 FROM T CROSS JOIN U");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithOnlyOuterJoinCondition()
        {
            // 外部結合の ON は、結合されない側の行も残すため絞り込みにならない。
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 FROM T LEFT JOIN U ON T.B = U.B",
                "DELETE T FROM T LEFT OUTER JOIN U ON T.B = U.B",
                "UPDATE T SET A = 1 FROM U RIGHT JOIN T ON T.B = U.B",
                "UPDATE T SET A = 1 FROM T FULL OUTER JOIN U ON T.B = U.B",
                "UPDATE T LEFT JOIN U ON T.B = U.B SET T.A = 1");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithOnlyOuterJoinConditionWithJoinHint()
        {
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 FROM T LEFT HASH JOIN U ON T.B = U.B",
                "DELETE T FROM T LEFT OUTER MERGE JOIN U ON T.B = U.B",
                "UPDATE T SET A = 1 FROM U RIGHT LOOP JOIN T ON T.B = U.B",
                "UPDATE T SET A = 1 FROM T FULL OUTER REMOTE JOIN U ON T.B = U.B");
        }

        [Fact]
        public void DetectsUpdateAndDeleteFollowedByStatementWithoutSemicolon()
        {
            // 次の文の WHERE は、 UPDATE / DELETE の対象を絞り込まない。
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 SELECT A FROM T WHERE B = 1",
                "DELETE FROM T INSERT INTO T (A) SELECT A FROM U WHERE B = 1",
                "UPDATE T SET A = 1 UPDATE U SET A = 1 WHERE B = 1",
                "DELETE FROM T MERGE INTO U USING V ON U.A = V.A WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DetectsUpdateAndDeleteAfterSetNocountOnWithoutSemicolon()
        {
            // SET NOCOUNT ON の後には、セミコロンなしで次の文が続くことが多い。
            AssertMissingWhereClause(
                "SET NOCOUNT ON DELETE FROM T",
                "SET NOCOUNT ON UPDATE T SET A = 1",
                "set nocount on delete from t",
                "SET NOCOUNT ON\r\nDELETE FROM T",
                "SET NOCOUNT ON DELETE FROM T SET NOCOUNT ON DELETE FROM U WHERE Id = @id",
                "UPDATE T SET A = 1 SET NOCOUNT ON SELECT 1");
            AssertAndInSetClause("SET NOCOUNT ON UPDATE T SET A = 1 AND B = 2 WHERE Id = @id");
            AssertNotDetected(
                "SET NOCOUNT ON DELETE FROM T WHERE A = @a",
                "SET NOCOUNT ON UPDATE T SET A = 1 WHERE B = @b");
        }

        [Fact]
        public void DetectsUpdateAndDeleteInCommonTableExpression()
        {
            AssertMissingWhereClause(
                "WITH X AS (DELETE FROM T RETURNING *) SELECT * FROM X WHERE A = 1",
                "WITH X AS (SELECT A FROM U WHERE B = 1), Y AS (UPDATE T SET A = 1 RETURNING *) SELECT * FROM Y",
                "WITH X AS MATERIALIZED (DELETE FROM T RETURNING *) SELECT * FROM X",
                "WITH X AS NOT MATERIALIZED (DELETE FROM T RETURNING *) SELECT * FROM X");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteWithFilter()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1 WHERE B = @b",
                "DELETE FROM T WHERE A = @a",
                "UPDATE T SET A = 1 WHERE CURRENT OF C",
                "UPDATE T SET A = (SELECT B FROM U) WHERE C = @c",
                "UPDATE T SET A = U.A FROM T JOIN U ON T.B = U.B",
                "UPDATE T JOIN U ON T.B = U.B SET T.A = U.A",
                "DELETE T FROM T INNER JOIN U ON T.B = U.B",
                "WITH X AS (SELECT A FROM U) DELETE FROM T WHERE A IN (SELECT A FROM X)",
                "WITH X AS (DELETE FROM T WHERE A = 1 RETURNING *) SELECT * FROM X",
                "UPDATE T WITH (ROWLOCK) SET A = 1 WHERE B = 1",
                "UPDATE T SET A = 1 WHERE B = 1 SELECT A FROM T");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteWithInnerJoinOrWhereWithOuterJoin()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1 FROM T INNER JOIN U ON T.B = U.B LEFT JOIN V ON U.C = V.C",
                "UPDATE T SET A = 1 FROM T LEFT JOIN U ON T.B = U.B WHERE U.B IS NULL",
                "DELETE T FROM T LEFT MERGE JOIN U ON T.B = U.B WHERE U.C = 1",
                "UPDATE T SET A = 1 FROM T INNER HASH JOIN U ON T.B = U.B");
        }

        [Fact]
        public void DetectsAndInSetClause()
        {
            AssertAndInSetClause(
                "UPDATE T SET A = 1 AND B = 2 WHERE Id = @id",
                "update t set a = 1 and b = 2 where id = @id",
                "UPDATE T SET A = @a AND B = @b WHERE Id = @id",
                "UPDATE T SET A = 1, B = 2 AND C = 3 WHERE Id = @id",
                "UPDATE TOP (10) T WITH (ROWLOCK) SET A = 1 AND B = 2 WHERE Id = @id",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.A = 1 AND T.B = 2",
                "UPDATE T SET A = CASE WHEN X = 1 AND Y = 2 THEN 1 END AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1 AND D = 2) AND E = 3 WHERE Id = @id",
                "UPDATE T SET (A, B) = (1, 2), C = 3 AND D = 4 WHERE Id = @id",
                "UPDATE T SET Output = 1 AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = Output AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = B IS DISTINCT FROM C AND D = 1 WHERE Id = @id",
                "WITH X AS (SELECT Id FROM U) UPDATE T SET A = 1 AND B = 2 WHERE Id IN (SELECT Id FROM X)",
                "WITH X AS (UPDATE T SET A = 1 AND B = 2 WHERE Id = @id RETURNING *) SELECT * FROM X",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1 AND B = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1 AND B = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1 AND B = 2");
        }

        [Fact]
        public void DoesNotDetectValidAndInUpdateStatements()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1, B = 2 WHERE C = 3 AND D = 4",
                "UPDATE T SET Flag = (A = 1 AND B = 2) WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN X = 1 AND Y = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1 AND D = 2) WHERE Id = @id",
                "UPDATE T SET InRange = X BETWEEN 1 AND 10 WHERE Id = @id",
                "UPDATE T SET A = U.A FROM U JOIN V ON U.Id = V.Id AND U.Key = V.Key WHERE T.Id = U.Id",
                "UPDATE T JOIN U ON T.Id = U.Id AND T.Key = U.Key SET T.A = 1, T.B = 2",
                "UPDATE T SET A = 1 OUTPUT INSERTED.A WHERE B = 1 AND C = 2",
                "UPDATE T SET A = 1 WHERE B = 1 RETURNING C = 1 AND D = 2",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1 WHEN NOT MATCHED AND U.B = 1 THEN INSERT (A) VALUES (U.A)",
                "SET @a = 1 AND 2",
                "SET NOCOUNT ON; SELECT A FROM T WHERE B = 1 AND C = 2",
                "ALTER TABLE T ADD FOREIGN KEY (A) REFERENCES U (A) ON UPDATE SET NULL",
                "SELECT A FROM T WHERE B = 1 AND C = 2 FOR UPDATE",
                "UPDATE T SET A = 'x AND y' WHERE Id = @id",
                "UPDATE T SET A = 1 -- AND B = 2\r\nWHERE Id = @id",
                "UPDATE T SET A = :and WHERE Id = @id",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1, B = (C = 1 AND D = 2)",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1 WHERE T.B = 2 AND T.C = 3",
                "CREATE TRIGGER trg ON T AFTER INSERT, UPDATE AS SET NOCOUNT ON IF @a = 1 AND @b = 2 SELECT 1",
                "CREATE TRIGGER trg ON T INSTEAD OF UPDATE AS SET NOCOUNT ON IF @a = 1 AND @b = 2 SELECT 1",
                "CREATE TRIGGER trg AFTER UPDATE ON T FOR EACH ROW SET @x = 1 AND 2",
                "CREATE TRIGGER trg BEFORE UPDATE ON T FOR EACH ROW SET NEW.A = NEW.B AND NEW.C",
                "GRANT SELECT, UPDATE ON T TO u SET @x = 1 AND 2",
                "SELECT A FROM T FOR NO KEY UPDATE SET @x = 1 AND 2");
        }

        [Fact]
        public void DetectsDuplicateColumnInSetClause()
        {
            AssertDuplicateColumnInSetClause(
                "UPDATE T SET A = 1, A = 2 WHERE Id = @id",
                "UPDATE T SET A = @a, B = @b, A = @c WHERE Id = @id",
                "UPDATE T SET T.A = 1, T.A = 2 WHERE Id = @id",
                "UPDATE T SET \"A\" = 1, \"A\" = 2 WHERE Id = @id",
                "UPDATE T SET [A] = 1, [A] = 2 WHERE Id = @id",
                "UPDATE T SET `A` = 1, `A` = 2 WHERE Id = @id",
                "UPDATE T SET T.[A] = 1, T.[A] = 2 WHERE Id = @id",
                "UPDATE T SET T.TRUE = 1, T.TRUE = 2 WHERE Id = @id",
                "UPDATE T SET A = 1, A += 2 WHERE Id = @id",
                "UPDATE T SET A += 1, A += 2 WHERE Id = @id",
                "UPDATE T SET Output = 1, Output = 2 WHERE Id = @id",
                "UPDATE T SET A = Output, A = 2 WHERE Id = @id",
                "UPDATE T SET (A, A) = (1, 2) WHERE Id = @id",
                "UPDATE T SET (A, B) = (1, 2), A = 3 WHERE Id = @id",
                "UPDATE T SET A = 1, (B, A) = (2, 3) WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN X = 1 THEN 1 ELSE 2 END, A = 3 WHERE Id = @id",
                "UPDATE T SET A = COALESCE(B, C), A = 2 WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1), A = 2 WHERE Id = @id",
                "UPDATE TOP (10) T WITH (ROWLOCK) SET A = 1, A = 2 WHERE Id = @id",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.A = 1, T.A = 2",
                "WITH X AS (UPDATE T SET A = 1, A = 2 WHERE Id = @id RETURNING *) SELECT * FROM X",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1, A = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1, A = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1, B = 2, A = 3");
        }

        [Fact]
        public void DoesNotDetectNonDuplicateAssignmentsInSetClause()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1, B = 2 WHERE Id = @id",
                "UPDATE T SET A = A + 1 WHERE Id = @id",
                "UPDATE T SET A = COALESCE(B, A), B = 2 WHERE Id = @id",
                "UPDATE T SET A = 1, a = 2 WHERE Id = @id",
                "UPDATE T SET \"A\" = 1, A = 2 WHERE Id = @id",
                "UPDATE T SET T.A = 1, A = 2 WHERE Id = @id",
                "UPDATE T1 JOIN T2 ON T1.Id = T2.Id SET T1.A = 1, T2.A = 2",
                "UPDATE T SET (A, B) = (1, 2), C = 3 WHERE Id = @id",
                "UPDATE T SET Arr[1] = 10, Arr[2] = 20 WHERE Id = @id",
                "UPDATE T SET XmlCol.modify('delete /a'), XmlCol.modify('delete /b') WHERE Id = @id",
                "UPDATE T SET (Comp).X = 1, (Comp).Y = 2 WHERE Id = @id",
                "UPDATE T SET @x = 1, @x = @x + 1, A = @x WHERE Id = @id",
                "UPDATE T SET A = 1 WHERE A = 2",
                "UPDATE T SET A = 1 OUTPUT B = INSERTED.B, A = DELETED.A WHERE Id = @id",
                "UPDATE T SET A = 1 WHERE Id = 1; UPDATE T SET A = 2 WHERE Id = 2",
                "WITH X AS (UPDATE T SET A = 1 WHERE Id = 1 RETURNING Id) UPDATE U SET A = 2 WHERE Id IN (SELECT Id FROM X)",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND U.Flag = 1 THEN UPDATE SET A = 1 WHEN MATCHED AND U.Flag = 2 THEN UPDATE SET A = 2");
        }

        [Fact]
        public void DetectsSelfAssignmentInSetClause()
        {
            AssertSelfAssignmentInSetClause(
                "UPDATE T SET Name = Name WHERE Id = @id",
                "update t set name=name where id = @id",
                "UPDATE T SET Name = Name, Age = @age WHERE Id = @id",
                "UPDATE T SET Age = @age, Name = Name WHERE Id = @id",
                "UPDATE T SET Age = COALESCE(@age, Age), Name = Name WHERE Id = @id",
                "UPDATE T SET T.Name = T.Name WHERE Id = @id",
                "UPDATE T SET [Name] = [Name] WHERE Id = @id",
                "UPDATE T SET \"Name\" = \"Name\" WHERE Id = @id",
                "UPDATE T SET `Name` = `Name` WHERE Id = @id",
                "UPDATE T SET Name = Name /* @name */ WHERE Id = @id",
                "UPDATE T SET Output = Output WHERE Id = @id",
                "UPDATE T SET End = End WHERE Id = @id",
                "UPDATE T SET T.CURRENT_TIMESTAMP = T.CURRENT_TIMESTAMP WHERE Id = @id",
                "UPDATE T SET [CURRENT_DATE] = [CURRENT_DATE] WHERE Id = @id",
                "UPDATE T SYSTIMESTAMP SET SYSTIMESTAMP.Name = SYSTIMESTAMP.Name WHERE Id = @id",
                "UPDATE T SET Name = Name OUTPUT INSERTED.Name WHERE Id = @id",
                "UPDATE T SET Name = Name FROM T JOIN U ON T.Id = U.Id",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.Name = T.Name",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.Name = T.Name;",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.Name = T.Name ORDER BY T.Id LIMIT 1",
                "WITH X AS (UPDATE T SET Name = Name WHERE Id = @id RETURNING *) SELECT * FROM X",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET T.Name = T.Name WHEN NOT MATCHED THEN INSERT (Id) VALUES (U.Id)",
                "INSERT INTO T (Id) VALUES (1) ON CONFLICT (Id) DO UPDATE SET Id = Id; UPDATE T SET Name = Name WHERE Id = @id");
        }

        [Fact]
        public void DetectsSelfAssignmentWithDifferentQuotationMarksInSetClause()
        {
            AssertSelfAssignmentInSetClause(
                "UPDATE T SET [Name] = Name WHERE Id = @id",
                "UPDATE T SET \"Name\" = Name WHERE Id = @id",
                "UPDATE T SET `Name` = Name WHERE Id = @id",
                "UPDATE T SET Name = [Name] WHERE Id = @id",
                "UPDATE T SET \"Name\" = [Name] WHERE Id = @id",
                "UPDATE T SET T.[Name] = T.Name WHERE Id = @id",
                "UPDATE T SET [T].[Name] = T.Name WHERE Id = @id",
                "UPDATE T SET T.Name = T.\"Name\" WHERE Id = @id",
                "UPDATE T SET T.Name = \"T\".Name WHERE Id = @id",
                "UPDATE T SET [Age] = @age, [Name] = Name WHERE Id = @id",
                "UPDATE T SET \"a\"\"b\" = [a\"b] WHERE Id = @id",
                "UPDATE T SET \"a]b\" = [a]]b] WHERE Id = @id",
                "UPDATE T SET User = [User] WHERE Id = @id",
                "UPDATE T SET User = User WHERE Id = @id",
                "UPDATE T SET T.[User] = T.User WHERE Id = @id");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfOtherValuesToQuotedColumnInSetClause()
        {
            AssertNotDetected(
                "UPDATE T SET [Name] = @Name WHERE Id = @id",
                "UPDATE T SET [Name] = 'Name' WHERE Id = @id",
                "UPDATE T SET [Name] = name WHERE Id = @id",
                "UPDATE T SET [Name] = T.Name WHERE Id = @id",
                "UPDATE T SET [Name] = Name + 'x' WHERE Id = @id",
                "UPDATE T SET [Upper] = Upper(Name) WHERE Id = @id",
                "UPDATE T SET [CASE] = CASE WHEN A = 1 THEN 1 END WHERE Id = @id",
                "INSERT INTO T (Id) VALUES (@id) ON DUPLICATE KEY UPDATE `Id` = Id");
            // 囲みの中の . は、修飾の区切りではない。
            AssertNotDetected("UPDATE T SET [Address.City] = Address.City FROM T JOIN Address ON T.Id = Address.Id");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfParametersToQuotedColumnInSetClause()
        {
            AssertNotDetected(
                "UPDATE T SET [@Name] = @Name WHERE Id = @id",
                "UPDATE T SET [$1] = $1 WHERE Id = $2",
                "UPDATE T SET [:Name] = :Name WHERE Id = :id");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfDoubleQuotedStringInSetClause()
        {
            // MySQL の既定の設定では、 "Name" は列ではなく文字列。
            AssertNotDetected(
                "UPDATE T SET Name = \"Name\" WHERE Id = @id",
                "UPDATE T SET `Name` = \"Name\" WHERE Id = @id",
                "UPDATE T SET [Name] = \"Name\" WHERE Id = @id");
        }

        [Fact]
        public void DoesNotTreatQuotationMarksInColumnNameAsEnclosingMarks()
        {
            // 外側の 1 組だけが囲みで、中の記号は列名の一部。
            AssertNotDetected(
                "UPDATE T SET \"[Name]\" = Name WHERE Id = @id",
                "UPDATE T SET \"\"\"Name\"\"\" = Name WHERE Id = @id",
                "UPDATE T SET \"Name]\" = Name WHERE Id = @id",
                "UPDATE T SET [`Name`] = Name WHERE Id = @id");
            // 閉じていない囲み。
            AssertNotDetected(
                "UPDATE T JOIN U ON T.Id = U.Id SET Name = \"",
                "UPDATE T JOIN U ON T.Id = U.Id SET Name = [Name");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfReservedValuesToQuotedColumnInSetClause()
        {
            // 囲まない右辺は、同じ名前の列ではなく、関数などの値になる。
            AssertNotDetected(
                "UPDATE T SET [DEFAULT] = DEFAULT WHERE Id = @id",
                "UPDATE T SET [User] = User WHERE Id = @id",
                "UPDATE T SET [CURRENT_USER] = CURRENT_USER, [SESSION_USER] = SESSION_USER, [SYSTEM_USER] = SYSTEM_USER WHERE Id = @id",
                "UPDATE T SET [CURRENT_TIMESTAMP] = CURRENT_TIMESTAMP WHERE Id = @id",
                "UPDATE T SET \"CURRENT_ROLE\" = CURRENT_ROLE, \"CURRENT_CATALOG\" = CURRENT_CATALOG, \"CURRENT_SCHEMA\" = CURRENT_SCHEMA WHERE Id = @id",
                "UPDATE T SET \"LOCALTIME\" = LOCALTIME, \"LOCALTIMESTAMP\" = LOCALTIMESTAMP WHERE Id = @id",
                "UPDATE T SET \"SYSDATE\" = SYSDATE, \"SESSIONTIMEZONE\" = SESSIONTIMEZONE, \"DBTIMEZONE\" = DBTIMEZONE WHERE Id = @id",
                "UPDATE T SET \"UID\" = UID, \"ROWNUM\" = ROWNUM WHERE Id = @id",
                "UPDATE T SET `UTC_DATE` = UTC_DATE, `UTC_TIME` = UTC_TIME, `UTC_TIMESTAMP` = UTC_TIMESTAMP WHERE Id = @id");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfOtherValuesInSetClause()
        {
            AssertNotDetected(
                "UPDATE T SET Name = @Name WHERE Id = @id",
                "UPDATE T SET Name = :Name WHERE Id = :id",
                "UPDATE T SET Name = 'Name' WHERE Id = @id",
                "UPDATE T SET Name = U.Name FROM U WHERE T.Id = U.Id",
                "UPDATE T SET A = B, B = A WHERE Id = @id",
                "UPDATE T SET A = A + 1 WHERE Id = @id",
                "UPDATE T SET A = A || 'x' WHERE Id = @id",
                "UPDATE T SET A = A::text WHERE Id = @id",
                "UPDATE T SET A = A DIV 2 WHERE Id = @id",
                "UPDATE T SET A = A COLLATE NOCASE WHERE Id = @id",
                "UPDATE T SET A = A AT TIME ZONE 'UTC' WHERE Id = @id",
                "UPDATE T SET A = A IS NULL WHERE Id = @id",
                "UPDATE T SET A = A IS DISTINCT FROM B WHERE Id = @id",
                "UPDATE T SET A = A[1] WHERE Id = @id",
                "UPDATE T SET Upper = Upper(Name) WHERE Id = @id",
                "UPDATE T SET A += A WHERE Id = @id",
                "UPDATE T SET A = B = B WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN B = @b THEN A ELSE @a END WHERE Id = @id",
                "UPDATE T SET @x = @x WHERE Id = @id",
                "UPDATE T SET A = 1 OUTPUT A = INSERTED.A WHERE Id = @id");
        }

        [Fact]
        public void DoesNotDetectAssignmentsOfCurrentDateAndTimeInSetClause()
        {
            // SQLite や Oracle では CURRENT_TIMESTAMP という名前の列も作れるが、修飾も引用もしない右辺は現在の日時になる。
            AssertNotDetected(
                "UPDATE T SET CURRENT_TIMESTAMP = CURRENT_TIMESTAMP WHERE Id = @id",
                "UPDATE T SET CURRENT_DATE = CURRENT_DATE, CURRENT_TIME = CURRENT_TIME WHERE Id = @id",
                "UPDATE T SET LOCALTIMESTAMP = LOCALTIMESTAMP, SYSTIMESTAMP = SYSTIMESTAMP WHERE Id = @id",
                "update t set current_timestamp = current_timestamp where id = @id");
        }

        [Fact]
        public void DoesNotDetectSelfAssignmentInUpsert()
        {
            // 重複した行を変えずに残すため (SQLite では RETURNING で既存の行を返すためにも)、意図して書くことがある。
            AssertNotDetected(
                "INSERT INTO T (Id, Name) VALUES (@id, @name) ON DUPLICATE KEY UPDATE Id = Id",
                "INSERT INTO T (Id, Name) VALUES (@id, @name) ON DUPLICATE KEY UPDATE Name = @name, T.Id = T.Id",
                "INSERT INTO T (Id, Name) VALUES (@id, @name) ON CONFLICT (Name) DO UPDATE SET Name = Name RETURNING Id");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteKeywordsInOtherStatements()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE B = @b FOR UPDATE",
                "INSERT INTO T (A) VALUES (1) ON DUPLICATE KEY UPDATE A = 2",
                "INSERT INTO T (A) VALUES (1) ON CONFLICT (A) DO UPDATE SET B = 2",
                "MERGE INTO T USING U ON T.A = U.A WHEN MATCHED THEN UPDATE SET B = U.B WHEN NOT MATCHED BY SOURCE THEN DELETE",
                "ALTER TABLE T ADD FOREIGN KEY (A) REFERENCES U (A) ON DELETE CASCADE ON UPDATE CASCADE",
                "ALTER TABLE T ADD FOREIGN KEY (A) REFERENCES U (A) ON UPDATE SET NULL ON DELETE SET NULL",
                "GRANT UPDATE, DELETE ON T TO U",
                "UPDATE STATISTICS T",
                "UPDATE STATISTICS T WITH FULLSCAN",
                "UPDATE STATISTICS T SET @x = 1 AND 2",
                "SELECT 'DELETE FROM T' FROM U WHERE A = @a",
                "SELECT A FROM T WHERE B = @b -- DELETE FROM T",
                "INSERT INTO T (A) VALUES (1)");
        }

        [Fact]
        public void DetectsUpdateOfTableNamedStatistics()
        {
            // UPDATE STATISTICS の直後にはテーブル名が来るため、直後が SET なら Statistics という名前のテーブルの更新。
            AssertMissingWhereClause(
                "UPDATE Statistics SET Hits = 0",
                "update statistics set hits = 0");
            AssertAndInSetClause("UPDATE Statistics SET A = 1 AND B = 2 WHERE Id = @id");
            AssertDuplicateColumnInSetClause("UPDATE Statistics SET A = 1, A = 2 WHERE Id = @id");
        }
    }
}
