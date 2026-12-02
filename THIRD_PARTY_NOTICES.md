# Third-Party Notices & Trademarks

This project incorporates or relies on third-party open-source components and references public modeling standards.

---

## Trademarks & Modeling Standards

- **ArchiMate®** is a registered trademark of **The Open Group** in the United States and other countries.
- **OMG®**, **UML®** (Unified Modeling Language), and **BPMN®** (Business Process Model and Notation) are registered trademarks of the **Object Management Group, Inc. (OMG)**.
- **Sparx EA** is a trademark of **Sparx Systems Pty Ltd**.

**Urbanist** is an independent project and is **not** affiliated with, endorsed by, or sponsored by The Open Group, the Object Management Group (OMG), or Sparx Systems.

---

## Included & Derived Open-Source Materials

### 1. ArchiMate 3.2 Relationship Matrix (`relationships.xml` from Archi)

The ArchiMate 3.2 relationship validation tables in:
- `backend/src/EaTool.Api/Domain/ArchiMateRelationshipMatrix.cs`
- `frontend/src/data/archimate32Matrix.ts`

were derived from the machine-readable `relationships.xml` distributed by the **Archi** project under the MIT License:

```text
Copyright (c) 2013-2024 Phillip Beauvoir, Jean-Baptiste Sarrodie, Bolton University

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

---

### 2. Inter Font

The self-hosted `Inter` webfont files (`frontend/public/fonts/inter-*.woff2`) are licensed under the **SIL Open Font License, Version 1.1 (OFL-1.1)**:
- Copyright 2016 The Inter Project Authors (<https://github.com/rsms/inter>)
- Full license text: `frontend/public/fonts/OFL.txt`

---

### 3. Runtime & Build Dependencies

All direct dependencies are resolved via NuGet and npm at build time. Notable licenses include:

- **ELK.js (`elkjs`)** – Dual-licensed under **Eclipse Public License 2.0 (EPL-2.0)** OR GPL-3.0-or-later (used by this project under **EPL-2.0**, unmodified). Source: <https://github.com/kieler/elkjs>
- **Vue 3, Pinia, Vue Router, Vite, Vue Flow, Lucide Vue Next** – MIT License / ISC License
- **TypeScript** – Apache License 2.0
- **ASP.NET Core, Entity Framework Core, SignalR, Microsoft.Extensions.AI, Azure.AI.OpenAI** – MIT License
- **JsonSchema.Net** – MIT License
- **MailKit** – MIT License
- **Npgsql** – PostgreSQL License
