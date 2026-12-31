namespace Bilrost.Csv;

/// <summary>
/// Maps one CSV row into an item. The row type is Bilrost's <see cref="CsvRow"/>, a
/// <c>ref struct</c> that hides the underlying parser, so this delegate cannot be a
/// <c>Func</c>: the row must be applied inside a synchronous scope.
/// </summary>
/// <typeparam name="T">The item type produced from one row.</typeparam>
/// <param name="row">Current row; columns are read through spans.</param>
public delegate T CsvRowFunc<T>(CsvRow row);

/// <summary>
/// Writes one item into a CSV row. The row type is Bilrost's <see cref="CsvWriterRow"/>, a
/// <c>ref struct</c> that hides the underlying parser, so this delegate cannot be an
/// <c>Action</c>: the row must be filled inside a synchronous scope.
/// </summary>
/// <typeparam name="T">The item type to write.</typeparam>
/// <param name="row">Row being built; columns are set with spans.</param>
/// <param name="item">The item to render.</param>
public delegate void CsvRowAction<T>(CsvWriterRow row, T item);