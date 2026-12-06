using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class SelectionFlowTests
{
    [TestMethod]
    public async Task ConfirmedCsvStillRejectsMissingAndDuplicateKeysWithoutChangingInput()
    {
        var path = Path.Combine(Path.GetTempPath(), "data-diff-ui-" + Guid.NewGuid().ToString("N") + ".csv");
        await File.WriteAllTextAsync(path, "id,txt\n1,one\n1,two\n\\N,missing\n,empty\n");
        var before = await File.ReadAllBytesAsync(path);
        try
        {
            var model = new MainWindowViewModel(new LocalSourceReader());
            foreach (var side in new[] { model.Left, model.Right })
            {
                side.Format = side.Formats.Single(f => f.Format == DatasetFormat.Csv);
                side.PathText = path;
                await side.LoadAsync();
                await side.ConfirmCsvAsync();
                side.SelectedKey = side.Columns.Single(c => c.Name == "id");
            }
            await model.ValidateAsync();
            Assert.IsFalse(model.IdentityValidated);
            StringAssert.Contains(model.Status, "2 ausentes y 1 grupos duplicados");
            StringAssert.Contains(model.Status, "bloqueada");
            CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(path));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task CsvRequiresExplicitTypesAndKeysThenInvalidatesOnEveryRelevantEdit()
    {
        var path = Path.Combine(Path.GetTempPath(), "data-diff-ui-" + Guid.NewGuid().ToString("N") + ".csv");
        await File.WriteAllTextAsync(path, "id,txt\n01,hello\n02,world\n");
        try
        {
            var model = new MainWindowViewModel(new LocalSourceReader());
            foreach (var side in new[] { model.Left, model.Right })
            {
                side.Format = side.Formats.Single(f => f.Format == DatasetFormat.Csv); side.PathText = path; await side.LoadAsync();
                Assert.IsFalse(side.CanSelectKey); Assert.IsNull(side.SelectedKey); Assert.IsFalse(model.CanValidate);
                Assert.IsTrue(side.Status.Contains("sin confirmar", StringComparison.Ordinal));
                await side.ConfirmCsvAsync(); Assert.IsTrue(side.CanSelectKey);
                side.SelectedKey = side.Columns.Single(c => c.Name == "id");
            }
            Assert.IsTrue(model.CanValidate); await model.ValidateAsync(); Assert.IsTrue(model.IdentityValidated);
            Assert.IsTrue(model.Status.Contains("Claves únicas", StringComparison.Ordinal));
            model.Left.CsvColumns.Single(c => c.Name == "id").SelectedType = "BIGINT";
            Assert.IsFalse(model.CanValidate); Assert.IsFalse(model.IdentityValidated); Assert.IsNull(model.Left.SelectedKey);
            await model.Left.ConfirmCsvAsync(); model.Left.SelectedKey = model.Left.Columns.Single(c => c.Name == "id");
            await model.ValidateAsync(); Assert.IsFalse(model.IdentityValidated); Assert.IsTrue(model.Status.Contains("mismo tipo", StringComparison.Ordinal));
            model.Left.Delimiter = model.Left.Delimiters.Single(d => d.Value == ';'); Assert.IsNull(model.Left.CurrentSchema);
            model.Right.NullMarker = "NULL"; Assert.IsNull(model.Right.CurrentSchema);
            model.Left.Format = model.Left.Formats.Single(f => f.Format == DatasetFormat.Parquet); Assert.HasCount(0, model.Left.Tables);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task InvalidCsvShowsReadableErrorWithoutEnablingValidation()
    {
        var path = Path.Combine(Path.GetTempPath(), "data-diff-ui-" + Guid.NewGuid().ToString("N") + ".csv");
        await File.WriteAllTextAsync(path, "id,ID\n1,2\n");
        try
        {
            var model = new MainWindowViewModel(new LocalSourceReader());
            model.Left.Format = model.Left.Formats.Single(f => f.Format == DatasetFormat.Csv); model.Left.PathText = path;
            await model.Left.LoadAsync(); Assert.IsFalse(model.CanValidate); Assert.IsTrue(model.CanOpen);
            Assert.IsTrue(model.Left.Status.Contains("duplicados", StringComparison.Ordinal)); Assert.IsNull(model.Left.CurrentSchema);
        }
        finally { File.Delete(path); }
    }
}
