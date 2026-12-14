using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Moq.Protected;

namespace Dibix.Tests
{
    [TestClass]
    public class MappingTest
    {
        [TestMethod]
        public void MultiMapper_WithoutProjection()
        {
            object[][] rows =
            {
                new object[] { new Character { Id = 1 }, new Name { FirstName = "Luke", LastName = "Skywalker" }, "Jedi Order", new Name { FirstName = "Obi-Wan", LastName = "Kenobi" } }
              , new object[] { new Character { Id = 1 }, new Name { FirstName = "Luke", LastName = "Skywalker" }, "Jedi Order", new Name { FirstName = "Yoda" } }
              , new object[] { new Character { Id = 1 }, new Name { FirstName = "Luke", LastName = "Skywalker" }, "New Republic", new Name { FirstName = "Obi-Wan", LastName = "Kenobi" } }
              , new object[] { new Character { Id = 1 }, new Name { FirstName = "Luke", LastName = "Skywalker" }, "New Republic", new Name { FirstName = "Yoda" } }
            };

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, new DatabaseAccessorOptions { BufferResult = false });
            Mock<ParametersVisitor> parametersVisitor = new Mock<ParametersVisitor>(MockBehavior.Strict);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            parametersVisitor.SetupGet(x => x.IsNotModified).Returns(false);
            accessor.Protected()
                    .Setup<IEnumerable<Character>>("QueryMany", new[] { typeof(Character) }, exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == parametersVisitor.Object), new[] { typeof(Character), typeof(Name), typeof(string), typeof(Name) }, ItExpr.IsAny<Func<object[], Character>>(), "x,x,x")
                    .Returns<string, CommandType, ParametersVisitor, Type[], Func<object[], Character>, string>((_, _, _, _, map, _) => rows.Select(map));
            parametersVisitor.Setup(x => x.VisitInputParameters(It.IsAny<InputParameterVisitor>()));

            Character result = accessor.Object.QuerySingle<Character>("commandText", CommandType.Text, parametersVisitor.Object, new[] { typeof(Character), typeof(Name), typeof(string), typeof(Name) }, "x,x,x");
            Assert.IsNotNull(result.Name);
            Assert.AreEqual("Luke", result.Name.FirstName);
            Assert.AreEqual("Skywalker", result.Name.LastName);
            Assert.HasCount(2, result.Affiliations);
            Assert.AreEqual("Jedi Order", result.Affiliations[0]);
            Assert.AreEqual("New Republic", result.Affiliations[1]);
            Assert.HasCount(2, result.Masters);
            Assert.AreEqual("Obi-Wan", result.Masters[0].FirstName);
            Assert.AreEqual("Kenobi", result.Masters[0].LastName);
            Assert.AreEqual("Yoda", result.Masters[1].FirstName);
            Assert.IsNull(result.Masters[1].LastName);
        }

        [TestMethod]
        public void MultiMapper_And_RecursiveMapper_WithoutProjection()
        {
            object[][] rows =
            {
                new object[] { new Category { Id = 9, Name = "SQL Server", ParentCategoryId = 6 },      null }
              , new object[] { new Category { Id = 1, Name = "Hardware" },                              null }
              , new object[] { new Category { Id = 2, Name = "Software" },                              new CategoryBlacklistEntry { UserId = 1 } }
              , new object[] { new Category { Id = 2, Name = "Software" },                              new CategoryBlacklistEntry { UserId = 2 } }
              , new object[] { new Category { Id = 3, Name = "Uncategorized" },                         null }
              , new object[] { new Category { Id = 4, Name = "Computer", ParentCategoryId = 1 },        null }
              , new object[] { new Category { Id = 5, Name = "Monitor", ParentCategoryId = 1 },         null }
              , new object[] { new Category { Id = 6, Name = "Developer Tools", ParentCategoryId = 2 }, null }
              , new object[] { new Category { Id = 7, Name = "Windows", ParentCategoryId = 2 },         null }
              , new object[] { new Category { Id = 8, Name = "Visual Studio", ParentCategoryId = 6 },   null }
            };

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, null);
            Mock<ParametersVisitor> parametersVisitor = new Mock<ParametersVisitor>(MockBehavior.Strict);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            accessor.Protected()
                    .Setup<IEnumerable<Category>>("QueryMany", new[] { typeof(Category) }, exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == parametersVisitor.Object), new[] { typeof(Category), typeof(CategoryBlacklistEntry) }, ItExpr.IsAny<Func<object[], Category>>(), "x")
                    .Returns<string, CommandType, ParametersVisitor, Type[], Func<object[], Category>, string>((_, _, _, _, map, _) => rows.Select(map));
            parametersVisitor.Setup(x => x.VisitInputParameters(It.IsAny<InputParameterVisitor>()));

            IList<Category> categories = accessor.Object.QueryMany<Category>("commandText", CommandType.Text, parametersVisitor.Object, new[] { typeof(Category), typeof(CategoryBlacklistEntry) }, "x").ToArray();
            Assert.IsNotNull(categories);
            Assert.HasCount(3, categories);

            Assert.AreEqual(1, categories[0].Id);
            Assert.AreEqual("Hardware", categories[0].Name);
            Assert.IsNull(categories[0].ParentCategoryId);
            Assert.HasCount(2, categories[0].Categories);
            Assert.AreEqual(4, categories[0].Categories[0].Id);
            Assert.AreEqual("Computer", categories[0].Categories[0].Name);
            Assert.AreEqual(1, categories[0].Categories[0].ParentCategoryId);
            Assert.IsFalse(categories[0].Categories[0].Categories.Any());
            Assert.IsFalse(categories[0].Categories[0].Blacklist.Any());
            Assert.AreEqual(5, categories[0].Categories[1].Id);
            Assert.AreEqual("Monitor", categories[0].Categories[1].Name);
            Assert.AreEqual(1, categories[0].Categories[1].ParentCategoryId);
            Assert.IsFalse(categories[0].Categories[1].Categories.Any());
            Assert.IsFalse(categories[0].Categories[1].Blacklist.Any());
            Assert.IsFalse(categories[0].Blacklist.Any());
            Assert.AreEqual(2, categories[1].Id);
            Assert.AreEqual("Software", categories[1].Name);
            Assert.IsNull(categories[1].ParentCategoryId);
            Assert.HasCount(2, categories[1].Categories);
            Assert.AreEqual(6, categories[1].Categories[0].Id);
            Assert.AreEqual("Developer Tools", categories[1].Categories[0].Name);
            Assert.AreEqual(2, categories[1].Categories[0].ParentCategoryId);
            Assert.HasCount(2, categories[1].Categories[0].Categories);
            Assert.AreEqual(9, categories[1].Categories[0].Categories[0].Id);
            Assert.AreEqual("SQL Server", categories[1].Categories[0].Categories[0].Name);
            Assert.AreEqual(6, categories[1].Categories[0].Categories[0].ParentCategoryId);
            Assert.IsFalse(categories[1].Categories[0].Categories[0].Categories.Any());
            Assert.IsFalse(categories[1].Categories[0].Categories[0].Blacklist.Any());
            Assert.AreEqual(8, categories[1].Categories[0].Categories[1].Id);
            Assert.AreEqual("Visual Studio", categories[1].Categories[0].Categories[1].Name);
            Assert.AreEqual(6, categories[1].Categories[0].Categories[1].ParentCategoryId);
            Assert.IsFalse(categories[1].Categories[0].Categories[1].Categories.Any());
            Assert.IsFalse(categories[1].Categories[0].Categories[1].Blacklist.Any());
            Assert.IsFalse(categories[1].Categories[0].Blacklist.Any());
            Assert.AreEqual(7, categories[1].Categories[1].Id);
            Assert.AreEqual("Windows", categories[1].Categories[1].Name);
            Assert.AreEqual(2, categories[1].Categories[1].ParentCategoryId);
            Assert.IsFalse(categories[1].Categories[1].Categories.Any());
            Assert.IsFalse(categories[1].Categories[1].Blacklist.Any());
            Assert.HasCount(2, categories[1].Blacklist);
            Assert.AreEqual(1, categories[1].Blacklist[0].UserId);
            Assert.AreEqual(2, categories[1].Blacklist[1].UserId);
            Assert.AreEqual(3, categories[2].Id);
            Assert.AreEqual("Uncategorized", categories[2].Name);
            Assert.IsNull(categories[2].ParentCategoryId);
            Assert.IsFalse(categories[2].Categories.Any());
            Assert.IsFalse(categories[2].Blacklist.Any());
        }

        [TestMethod]
        public void MultiMapper_WithProjection()
        {
            object[][] rows =
            {
                new object[] { new Name { FirstName = "Darth", LastName = "Vader" }, new Name { FirstName = "Anakin", LastName = "Skywalker" } }
            };

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, null);
            Mock<MultipleResultReader> multipleResultReader = new Mock<MultipleResultReader>(MockBehavior.Strict, null, null, null, null, null);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            accessor.Protected()
                    .Setup<IMultipleResultReader>("QueryMultiple", exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == ParametersVisitor.Empty))
                    .Returns(multipleResultReader.Object);
            multipleResultReader.Setup(x => x.Dispose());
            multipleResultReader.Protected()
                                .Setup<IEnumerable<CharacterInfo>>("ReadMany", new[] { typeof(CharacterInfo) }, exactParameterMatch: true, new[] { typeof(Name), typeof(Name) }, ItExpr.IsAny<Func<object[], CharacterInfo>>(), "x", true)
                                .Returns<Type[], Func<object[], CharacterInfo>, string, bool>((_, map, _, _) => rows.Select(map));


            using (IMultipleResultReader reader = ((IDatabaseAccessor)accessor.Object).QueryMultiple("commandText", CommandType.Text, ParametersVisitor.Empty))
            {
                CharacterInfo result = reader.ReadMany<CharacterInfo>(new[] { typeof(Name), typeof(Name) }, "x").Single();
                Assert.IsNotNull(result.Name);
                Assert.AreEqual("Darth", result.Name.FirstName);
                Assert.AreEqual("Vader", result.Name.LastName);
                Assert.IsNotNull(result.Name);
                Assert.AreEqual("Anakin", result.AlternateName.FirstName);
                Assert.AreEqual("Skywalker", result.AlternateName.LastName);
            }
        }

        [TestMethod]
        public void MultiMapper_ManyRootsWithNestedCollections_LooksUpEachCachedEntityByItsKey()
        {
            const int rowCount = 1000;
            const int cellsPerRow = 5;
            object[][] records = Enumerable.Range(1, rowCount)
                                           .SelectMany(rowIndex => Enumerable.Range(1, cellsPerRow)
                                                                             .Select(columnIndex => new object[]
                                                                             {
                                                                                 new GridRow { RowIndex = rowIndex }
                                                                               , new GridCell { RowIndex = rowIndex, ColumnIndex = columnIndex }
                                                                               , new GridValue { Text = $"{rowIndex}/{columnIndex}" }
                                                                             }))
                                           .ToArray();

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, null);
            Mock<ParametersVisitor> parametersVisitor = new Mock<ParametersVisitor>(MockBehavior.Strict);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            accessor.Protected()
                    .Setup<IEnumerable<GridRow>>("QueryMany", new[] { typeof(GridRow) }, exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == parametersVisitor.Object), new[] { typeof(GridRow), typeof(GridCell), typeof(GridValue) }, ItExpr.IsAny<Func<object[], GridRow>>(), "x,x")
                    .Returns<string, CommandType, ParametersVisitor, Type[], Func<object[], GridRow>, string>((_, _, _, _, map, _) => records.Select(map));
            parametersVisitor.Setup(x => x.VisitInputParameters(It.IsAny<InputParameterVisitor>()));

            GridRowKeyReads.Reset();
            IList<GridRow> rows = accessor.Object.QueryMany<GridRow>("commandText", CommandType.Text, parametersVisitor.Object, new[] { typeof(GridRow), typeof(GridCell), typeof(GridValue) }, "x,x").ToArray();

            Assert.HasCount(rowCount, rows);
            Assert.IsTrue(rows.All(x => x.Cells.Count == cellsPerRow && x.Cells.All(y => y.RowIndex == x.RowIndex && y.Values.Count == 1)));
            Assert.AreEqual("1000/5", rows[rowCount - 1].Cells[cellsPerRow - 1].Values[0].Text);

            // A cached entity is found through its key's hash: the key is read a constant number of times per record, not once per entity cached so far.
            Assert.IsLessThan(10 * records.Length, GridRowKeyReads.Count);
        }

        [TestMethod]
        public void MultiMapper_ManyChildrenInOneCollection_LooksUpEachCollectedEntityByItsKey()
        {
            const int keyCount = 1000;
            const int valuesPerKey = 3;
            object[][] records = Enumerable.Range(1, keyCount)
                                           .SelectMany(keyId => Enumerable.Range(1, valuesPerKey)
                                                                          .Select(valueIndex => new object[]
                                                                          {
                                                                              new TranslationCategory { Id = 1 }
                                                                            , new TranslationKey { Id = keyId }
                                                                            , new TranslationValue { Text = $"{keyId}/{valueIndex}" }
                                                                          }))
                                           .ToArray();

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, null);
            Mock<ParametersVisitor> parametersVisitor = new Mock<ParametersVisitor>(MockBehavior.Strict);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            accessor.Protected()
                    .Setup<IEnumerable<TranslationCategory>>("QueryMany", new[] { typeof(TranslationCategory) }, exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == parametersVisitor.Object), new[] { typeof(TranslationCategory), typeof(TranslationKey), typeof(TranslationValue) }, ItExpr.IsAny<Func<object[], TranslationCategory>>(), "x,x")
                    .Returns<string, CommandType, ParametersVisitor, Type[], Func<object[], TranslationCategory>, string>((_, _, _, _, map, _) => records.Select(map));
            parametersVisitor.Setup(x => x.VisitInputParameters(It.IsAny<InputParameterVisitor>()));

            TranslationKeyReads.Reset();
            IList<TranslationCategory> categories = accessor.Object.QueryMany<TranslationCategory>("commandText", CommandType.Text, parametersVisitor.Object, new[] { typeof(TranslationCategory), typeof(TranslationKey), typeof(TranslationValue) }, "x,x").ToArray();

            Assert.HasCount(1, categories);
            Assert.HasCount(keyCount, categories[0].Keys);
            Assert.IsTrue(categories[0].Keys.Select((x, i) => x.Id == i + 1 && x.Values.Count == valuesPerKey).All(x => x));
            Assert.AreEqual("1000/3", categories[0].Keys[keyCount - 1].Values[valuesPerKey - 1].Text);

            // A collected entity is found through its key's hash: the key is read a constant number of times per record, not once per entity collected so far.
            Assert.IsLessThan(10 * records.Length, TranslationKeyReads.Count);
        }

        [TestMethod]
        public void MultiMapper_UninitializedCollection_ThrowsDescriptiveException()
        {
            object[][] records =
            {
                new object[] { new UninitializedCollectionOwner { Id = 1 }, new TranslationValue { Text = "Value" } }
            };

            Mock<DbConnection> connection = new Mock<DbConnection>(MockBehavior.Strict);
            Mock<DatabaseAccessor> accessor = new Mock<DatabaseAccessor>(connection.Object, null);
            Mock<ParametersVisitor> parametersVisitor = new Mock<ParametersVisitor>(MockBehavior.Strict);

            connection.Protected().Setup(nameof(IDisposable.Dispose), exactParameterMatch: true, false);
            accessor.Protected()
                    .Setup<IEnumerable<UninitializedCollectionOwner>>("QueryMany", new[] { typeof(UninitializedCollectionOwner) }, exactParameterMatch: true, "commandText", CommandType.Text, ItExpr.Is<ParametersVisitor>(x => x == parametersVisitor.Object), new[] { typeof(UninitializedCollectionOwner), typeof(TranslationValue) }, ItExpr.IsAny<Func<object[], UninitializedCollectionOwner>>(), "x")
                    .Returns<string, CommandType, ParametersVisitor, Type[], Func<object[], UninitializedCollectionOwner>, string>((_, _, _, _, map, _) => records.Select(map));
            parametersVisitor.Setup(x => x.VisitInputParameters(It.IsAny<InputParameterVisitor>()));

            InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => accessor.Object.QueryMany<UninitializedCollectionOwner>("commandText", CommandType.Text, parametersVisitor.Object, new[] { typeof(UninitializedCollectionOwner), typeof(TranslationValue) }, "x").ToArray());
            Assert.AreEqual($"Collection property '{nameof(UninitializedCollectionOwner.Values)}' of type '{typeof(UninitializedCollectionOwner)}' is not initialized", exception.Message);
        }

        private sealed class UninitializedCollectionOwner
        {
            [Key]
            public int Id { get; set; }

            public IList<TranslationValue> Values { get; }
        }

        private static class TranslationKeyReads
        {
            private static int count;

            public static int Count => count;

            public static void Reset() => count = 0;

            public static void Increment() => System.Threading.Interlocked.Increment(ref count);
        }

        private sealed class TranslationCategory
        {
            [Key]
            public int Id { get; set; }

            public IList<TranslationKey> Keys { get; } = new Collection<TranslationKey>();
        }

        private sealed class TranslationKey
        {
            private int id;

            [Key]
            public int Id
            {
                get
                {
                    TranslationKeyReads.Increment();
                    return this.id;
                }
                set => this.id = value;
            }

            public IList<TranslationValue> Values { get; } = new Collection<TranslationValue>();
        }

        private sealed class TranslationValue
        {
            public string Text { get; set; }
        }

        private static class GridRowKeyReads
        {
            private static int count;

            public static int Count => count;

            public static void Reset() => count = 0;

            public static void Increment() => System.Threading.Interlocked.Increment(ref count);
        }

        private sealed class GridRow
        {
            private int rowIndex;

            [Key]
            public int RowIndex
            {
                get
                {
                    GridRowKeyReads.Increment();
                    return this.rowIndex;
                }
                set => this.rowIndex = value;
            }

            public IList<GridCell> Cells { get; } = new Collection<GridCell>();
        }

        private sealed class GridCell
        {
            [Key]
            public int RowIndex { get; set; }

            [Key]
            public int ColumnIndex { get; set; }

            public IList<GridValue> Values { get; } = new Collection<GridValue>();
        }

        private sealed class GridValue
        {
            public string Text { get; set; }
        }

        private sealed class Character
        {
            [Key]
            public int Id { get; set; }

            public Name Name { get; set; }
            public IList<string> Affiliations { get; }
            public IList<Name> Masters { get; }

            public Character()
            {
                this.Affiliations = new Collection<string>();
                this.Masters = new Collection<Name>();
            }
        }

        private sealed class CharacterInfo
        {
            public Name Name { get; set; }
            public Name AlternateName { get; set; }
        }

        private sealed class Name
        {
            [Key]
            public string FirstName { get; set; }

            [Key]
            public string LastName { get; set; }
        }

        private sealed class Category
        {
            [Key]
            public int Id { get; set; }
            public string Name { get; set; }
            public IList<Category> Categories { get; }
            public IList<CategoryBlacklistEntry> Blacklist { get; }

            [Discriminator]
            public int? ParentCategoryId { get; set; }

            public Category()
            {
                this.Categories = new Collection<Category>();
                this.Blacklist = new Collection<CategoryBlacklistEntry>();
            }
        }

        private sealed class CategoryBlacklistEntry
        {
            [Key]
            public int UserId { get; set; }
        }
    }
}
