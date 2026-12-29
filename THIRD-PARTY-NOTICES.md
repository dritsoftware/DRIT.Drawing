# Third-party notices

DRIT.Drawing is released under the MIT licence (see `LICENSE`). The following third-party material is part of it.

## jxrlib (JPEG XR reference implementation)

The variable-length code tables and the table of adaptive-Huffman deltas of the JPEG XR reader
(`DRIT.Drawing/Codecs/JpegXr/JxrTables.cs`) were generated from the tables in jxrlib
(`image/sys/adapthuff.c`; the JPEG XR reference implementation that Microsoft released as open source), which is distributed under the BSD 2-Clause licence:

```
BSD 2-Clause License

Copyright © Microsoft Corp.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

The rest of the JPEG XR reader was written from the specification (ITU-T T.832 | ISO/IEC 29199-2) and checked against the
decoder of Windows.

Microsoft has published a patent promise for the JPEG XR format. It is not part of this licence; read it if you ship the reader
in a product.
