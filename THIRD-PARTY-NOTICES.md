# Third-Party Notices

This repository's own code is licensed under the MIT License in [`LICENSE`](LICENSE). It also
carries content derived from other projects, reproduced here with each project's notice as its
license requires.

The packages also contain the libraries listed below. The build of each package compares the versioned entries
with the libraries that go into it, and fails on a missing entry and on one too many. Every package and
archive with libraries in it also carries their own license files, one folder for each package, in
`licenses/`; a native one also those of the .NET and ASP.NET Core runtime. Build-only analyzers, test
dependencies and AppHost dependencies are not part of that list.

## OpenCode .NET SDK

<!-- native-package: OpenCodeDotNet.Sdk/2.2.2 -->

Source project: [opencode-dotnet/opencode-sdk-dotnet](https://github.com/opencode-dotnet/opencode-sdk-dotnet)

Derived content in this repository: the engineering conventions, adapted to this product. That
covers the agent entry point (`AGENTS.md`), the engineering canon under `docs/engineering/`, the
ADR policy in `docs/adr/README.md`, and the build and analyzer configuration (`.editorconfig`,
`BannedSymbols.txt`, `Directory.Build.props`, `Directory.Packages.props`). No SDK
implementation source is vendored here. The packages contain the library; what it derives from OpenCode and
other projects is in its own notices, in `licenses/`. Its notice follows.

```
MIT License

Copyright (c) 2026 Deniz İrgin

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Native runtime dependencies

### Microsoft.Extensions packages

<!-- native-package: Microsoft.Extensions.AI.Abstractions/11.1.0 -->
<!-- native-package: Microsoft.Extensions.AmbientMetadata.Application/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Compliance.Abstractions/10.10.0 -->
<!-- native-package: Microsoft.Extensions.DependencyInjection.AutoActivation/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Diagnostics.ExceptionSummarization/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Http.Diagnostics/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Http.Resilience/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Resilience/10.10.0 -->
<!-- native-package: Microsoft.Extensions.ServiceDiscovery/10.10.0 -->
<!-- native-package: Microsoft.Extensions.ServiceDiscovery.Abstractions/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Telemetry/10.10.0 -->
<!-- native-package: Microsoft.Extensions.Telemetry.Abstractions/10.10.0 -->

Source: `dotnet/extensions`, commits `ec513f282588f3913b27da41b51bca01c333b3a7`
(AI.Abstractions) and `02107c65bab30aad9e35b5133ed643eaa77bccd8` (the other packages),
as identified by their NuGet repository metadata. Both commits carry this `LICENSE`:

```text
The MIT License (MIT)

Copyright (c) .NET Foundation. All rights reserved.

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The package metadata additionally states: © Microsoft Corporation. All rights reserved.

### Polly

<!-- native-package: Polly.Core/8.4.2 -->
<!-- native-package: Polly.Extensions/8.4.2 -->
<!-- native-package: Polly.RateLimiting/8.4.2 -->

Source: `App-vNext/Polly`, commit `077cf388fc5a85a7f6cd0fdcb2b68d17a898019e`,
as identified by the resolved packages. Package copyright: Copyright (c) 2024, App vNext.
The commit's `LICENSE` follows without changing its copyright years:

```text
BSD 3-Clause License

Copyright (c) 2015-2023, App vNext

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
   contributors may be used to endorse or promote products derived from
   this software without specific prior written permission.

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

### Model Context Protocol C# SDK

<!-- native-package: ModelContextProtocol/2.5.0 -->
<!-- native-package: ModelContextProtocol.Core/2.5.0 -->
<!-- native-package: ModelContextProtocol.AspNetCore/2.5.0 -->

Source: `modelcontextprotocol/csharp-sdk`, commit
`4e4544d127659e0966aeaa404c12932cc0e1572f`, as identified by the packages.
Copyright (c) 2024-2026 Model Context Protocol a Series of LF Projects, LLC.
Its `LICENSE` states:

> The MCP project is undergoing a licensing transition from the MIT License to the Apache
> License, Version 2.0 ("Apache-2.0"). All new code and specification contributions to the
> project are licensed under Apache-2.0. Documentation contributions (excluding specifications)
> are licensed under CC-BY-4.0.
>
> Contributions for which relicensing consent has been obtained are licensed under Apache-2.0.
> Contributions made by authors who originally licensed their work under the MIT License and
> who have not yet granted explicit permission to relicense remain licensed under the MIT License.
>
> No rights beyond those granted by the applicable original license are conveyed for such
> contributions.

The Apache-2.0 terms are reproduced below. Its MIT terms are:

```text
MIT License

Copyright (c) 2024-2026 Model Context Protocol a Series of LF Projects, LLC.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The SDK's `THIRD-PARTY-NOTICES.txt` additionally attributes mcpdotnet to
Copyright (c) 2024 Peder Holdgaard Pedersen under the same MIT permission, condition and
disclaimer above; Polyfills to Copyright (c) .NET Foundation and Contributors under the MIT
notice reproduced in the Aspire ServiceDefaults section; and URI Template Tests to
Copyright 2011- The Authors under Apache-2.0. URI Template Tests are test material, not
redistributed product code. No SDK source was modified or vendored here.

### OpenTelemetry

<!-- native-package: OpenTelemetry/1.21.0 -->
<!-- native-package: OpenTelemetry.Api/1.21.0 -->
<!-- native-package: OpenTelemetry.Api.ProviderBuilderExtensions/1.21.0 -->
<!-- native-package: OpenTelemetry.Exporter.OpenTelemetryProtocol/1.21.0 -->
<!-- native-package: OpenTelemetry.Extensions.Hosting/1.21.0 -->
<!-- native-package: OpenTelemetry.Instrumentation.AspNetCore/1.21.0 -->
<!-- native-package: OpenTelemetry.Instrumentation.Http/1.21.0 -->
<!-- native-package: OpenTelemetry.Instrumentation.Runtime/1.21.0 -->

Copyright The OpenTelemetry Authors. Licensed under Apache-2.0, reproduced below.
Source commits from package metadata:

- `open-telemetry/opentelemetry-dotnet`: `51c6db11dadde6ed5019af4f42332860f1a5d8da`.
- `open-telemetry/opentelemetry-dotnet-contrib`: `2b12c9bf9d97572dc8e351ded2d4fe2ded5d2bd3`
  (ASP.NET Core), `f89e2f845da1ebaedc26a28f74e7ca573247c6e7` (HTTP),
  `0ef1fd9f0a1bc00a6b418e4ad5c61f88481da16a` (Runtime).

The core repository's `THIRD-PARTY-NOTICES.TXT` additionally attributes .NET to
Copyright (c) .NET Foundation and Contributors under the MIT notice reproduced in the
Aspire ServiceDefaults section, and gRPC for .NET to Copyright 2019 The gRPC Authors under
Apache-2.0. These notices are retained even when the linker removes the corresponding code.

### Packages of the .NET runtime distribution

<!-- native-package: Microsoft.Extensions.Caching.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Configuration.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.DependencyInjection.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Diagnostics.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.FileProviders.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Hosting.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Logging.Abstractions/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Options/11.0.1 -->
<!-- native-package: Microsoft.Extensions.Primitives/11.0.1 -->
<!-- native-package: System.Diagnostics.DiagnosticSource/11.0.1 -->

Copyright © Microsoft Corporation. All rights reserved. MIT licensed. The MCP C# SDK and OpenTelemetry bring these packages, which
belong to the .NET runtime distribution; the complete `THIRD-PARTY-NOTICES.TXT` of each package travels with it, together
with the MIT license and the third-party notices of the .NET runtime.

### Apache License, Version 2.0

The following text is from OpenTelemetry's `LICENSE.TXT` at the commit identified above.
It supplies the Apache-2.0 terms for the MCP C# SDK, OpenTelemetry, and the attributed Apache
components above.

```text
                                 Apache License
                           Version 2.0, January 2004
                        http://www.apache.org/licenses/

   TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION

   1. Definitions.

      "License" shall mean the terms and conditions for use, reproduction,
      and distribution as defined by Sections 1 through 9 of this document.

      "Licensor" shall mean the copyright owner or entity authorized by
      the copyright owner that is granting the License.

      "Legal Entity" shall mean the union of the acting entity and all
      other entities that control, are controlled by, or are under common
      control with that entity. For the purposes of this definition,
      "control" means (i) the power, direct or indirect, to cause the
      direction or management of such entity, whether by contract or
      otherwise, or (ii) ownership of fifty percent (50%) or more of the
      outstanding shares, or (iii) beneficial ownership of such entity.

      "You" (or "Your") shall mean an individual or Legal Entity
      exercising permissions granted by this License.

      "Source" form shall mean the preferred form for making modifications,
      including but not limited to software source code, documentation
      source, and configuration files.

      "Object" form shall mean any form resulting from mechanical
      transformation or translation of a Source form, including but
      not limited to compiled object code, generated documentation,
      and conversions to other media types.

      "Work" shall mean the work of authorship, whether in Source or
      Object form, made available under the License, as indicated by a
      copyright notice that is included in or attached to the work
      (an example is provided in the Appendix below).

      "Derivative Works" shall mean any work, whether in Source or Object
      form, that is based on (or derived from) the Work and for which the
      editorial revisions, annotations, elaborations, or other modifications
      represent, as a whole, an original work of authorship. For the purposes
      of this License, Derivative Works shall not include works that remain
      separable from, or merely link (or bind by name) to the interfaces of,
      the Work and Derivative Works thereof.

      "Contribution" shall mean any work of authorship, including
      the original version of the Work and any modifications or additions
      to that Work or Derivative Works thereof, that is intentionally
      submitted to Licensor for inclusion in the Work by the copyright owner
      or by an individual or Legal Entity authorized to submit on behalf of
      the copyright owner. For the purposes of this definition, "submitted"
      means any form of electronic, verbal, or written communication sent
      to the Licensor or its representatives, including but not limited to
      communication on electronic mailing lists, source code control systems,
      and issue tracking systems that are managed by, or on behalf of, the
      Licensor for the purpose of discussing and improving the Work, but
      excluding communication that is conspicuously marked or otherwise
      designated in writing by the copyright owner as "Not a Contribution."

      "Contributor" shall mean Licensor and any individual or Legal Entity
      on behalf of whom a Contribution has been received by Licensor and
      subsequently incorporated within the Work.

   2. Grant of Copyright License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      copyright license to reproduce, prepare Derivative Works of,
      publicly display, publicly perform, sublicense, and distribute the
      Work and such Derivative Works in Source or Object form.

   3. Grant of Patent License. Subject to the terms and conditions of
      this License, each Contributor hereby grants to You a perpetual,
      worldwide, non-exclusive, no-charge, royalty-free, irrevocable
      (except as stated in this section) patent license to make, have made,
      use, offer to sell, sell, import, and otherwise transfer the Work,
      where such license applies only to those patent claims licensable
      by such Contributor that are necessarily infringed by their
      Contribution(s) alone or by combination of their Contribution(s)
      with the Work to which such Contribution(s) was submitted. If You
      institute patent litigation against any entity (including a
      cross-claim or counterclaim in a lawsuit) alleging that the Work
      or a Contribution incorporated within the Work constitutes direct
      or contributory patent infringement, then any patent licenses
      granted to You under this License for that Work shall terminate
      as of the date such litigation is filed.

   4. Redistribution. You may reproduce and distribute copies of the
      Work or Derivative Works thereof in any medium, with or without
      modifications, and in Source or Object form, provided that You
      meet the following conditions:

      (a) You must give any other recipients of the Work or
          Derivative Works a copy of this License; and

      (b) You must cause any modified files to carry prominent notices
          stating that You changed the files; and

      (c) You must retain, in the Source form of any Derivative Works
          that You distribute, all copyright, patent, trademark, and
          attribution notices from the Source form of the Work,
          excluding those notices that do not pertain to any part of
          the Derivative Works; and

      (d) If the Work includes a "NOTICE" text file as part of its
          distribution, then any Derivative Works that You distribute must
          include a readable copy of the attribution notices contained
          within such NOTICE file, excluding those notices that do not
          pertain to any part of the Derivative Works, in at least one
          of the following places: within a NOTICE text file distributed
          as part of the Derivative Works; within the Source form or
          documentation, if provided along with the Derivative Works; or,
          within a display generated by the Derivative Works, if and
          wherever such third-party notices normally appear. The contents
          of the NOTICE file are for informational purposes only and
          do not modify the License. You may add Your own attribution
          notices within Derivative Works that You distribute, alongside
          or as an addendum to the NOTICE text from the Work, provided
          that such additional attribution notices cannot be construed
          as modifying the License.

      You may add Your own copyright statement to Your modifications and
      may provide additional or different license terms and conditions
      for use, reproduction, or distribution of Your modifications, or
      for any such Derivative Works as a whole, provided Your use,
      reproduction, and distribution of the Work otherwise complies with
      the conditions stated in this License.

   5. Submission of Contributions. Unless You explicitly state otherwise,
      any Contribution intentionally submitted for inclusion in the Work
      by You to the Licensor shall be under the terms and conditions of
      this License, without any additional terms or conditions.
      Notwithstanding the above, nothing herein shall supersede or modify
      the terms of any separate license agreement you may have executed
      with Licensor regarding such Contributions.

   6. Trademarks. This License does not grant permission to use the trade
      names, trademarks, service marks, or product names of the Licensor,
      except as required for reasonable and customary use in describing the
      origin of the Work and reproducing the content of the NOTICE file.

   7. Disclaimer of Warranty. Unless required by applicable law or
      agreed to in writing, Licensor provides the Work (and each
      Contributor provides its Contributions) on an "AS IS" BASIS,
      WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
      implied, including, without limitation, any warranties or conditions
      of TITLE, NON-INFRINGEMENT, MERCHANTABILITY, or FITNESS FOR A
      PARTICULAR PURPOSE. You are solely responsible for determining the
      appropriateness of using or redistributing the Work and assume any
      risks associated with Your exercise of permissions under this License.

   8. Limitation of Liability. In no event and under no legal theory,
      whether in tort (including negligence), contract, or otherwise,
      unless required by applicable law (such as deliberate and grossly
      negligent acts) or agreed to in writing, shall any Contributor be
      liable to You for damages, including any direct, indirect, special,
      incidental, or consequential damages of any character arising as a
      result of this License or out of the use or inability to use the
      Work (including but not limited to damages for loss of goodwill,
      work stoppage, computer failure or malfunction, or any and all
      other commercial damages or losses), even if such Contributor
      has been advised of the possibility of such damages.

   9. Accepting Warranty or Additional Liability. While redistributing
      the Work or Derivative Works thereof, You may choose to offer,
      and charge a fee for, acceptance of support, warranty, indemnity,
      or other liability obligations and/or rights consistent with this
      License. However, in accepting such obligations, You may act only
      on Your own behalf and on Your sole responsibility, not on behalf
      of any other Contributor, and only if You agree to indemnify,
      defend, and hold each Contributor harmless for any liability
      incurred by, or claims asserted against, such Contributor by reason
      of your accepting any such warranty or additional liability.

   END OF TERMS AND CONDITIONS

   APPENDIX: How to apply the Apache License to your work.

      To apply the Apache License to your work, attach the following
      boilerplate notice, with the fields enclosed by brackets "[]"
      replaced with your own identifying information. (Don't include
      the brackets!)  The text should be enclosed in the appropriate
      comment syntax for the file format. We also recommend that a
      file or class name and description of purpose be included on the
      same "printed page" as the copyright notice for easier
      identification within third-party archives.

   Copyright [yyyy] [name of copyright owner]

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
```

## Aspire ServiceDefaults template

Source project: [microsoft/aspire](https://github.com/microsoft/aspire), tag `v13.6.4`, path
`src/Aspire.ProjectTemplates/templates/aspire-servicedefaults/`.

Derived content in this repository: `src/OpenCode.Mcp.ServiceDefaults/`, adapted from the standard
ServiceDefaults template. The source repository's `LICENSE.TXT` notice follows.

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
