# Examples

These files are not part of the build. The tests of OpenBIOS are in
[`tests`](../../tests/README.md), and `forth/bootstrap/hayes.fs` tests the
Forth core.

- `fract.fs` draws the Mandelbrot set as text. Put it on a disk, load it with
  `boot disk:1,\fract.fs`, and type `fract`.
- `framebuffer-test.fs` draws on a display without the driver. The display
  must be PCI device 0 and have 1280 bytes in each line, so change the file
  for your machine.
