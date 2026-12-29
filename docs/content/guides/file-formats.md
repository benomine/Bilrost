# File formats

Bifrost has separate packages for common batch file formats. Add only the adapter packages the job
needs; the core job and step model remains the same.

| Package | Use |
|---|---|
| `Bifrost.Csv` | CSV item readers and writers, built on Sep |
| `Bifrost.Excel` | Excel (`.xlsx`) item readers and writers, built on MiniExcel |
| `Bifrost.FixedWidth` | Fixed-width records, with column spans and padding support |

Fixed-width parsing supports spaces and tabs as padding and supports zero-padding columns. Map input
records into application types in the reader, then validate or transform those values in a processor.
Use a writer to batch the output to the destination.

The adapter packages are listed in the [package reference](../reference/packages.md). For exact
constructor options and mapping details, use the API exposed by the version of the package installed
in your project.
