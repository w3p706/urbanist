# Contributing to Urbanist

Thank you for your interest in contributing to **Urbanist**!

## Ways to Contribute

- **Bug reports & feature requests:** Open an issue with clear reproduction steps or a concrete use case.
- **Pull requests:** Fork the repository, create a feature branch, ensure all tests and builds pass, and submit a pull request.

### Local Verification Before Submitting

```bash
# Backend tests
dotnet test backend/EaTool.sln

# Frontend typecheck & production build
cd frontend && npm run build
```

## Licensing & Contributor Agreement

Urbanist is distributed under the **Elastic License 2.0 (ELv2)** (see [`LICENSE`](LICENSE)).

By submitting a contribution (code, documentation, schemas, or sample models) to this repository, you confirm that:
1. You are the original author of the contribution (or have the necessary rights to submit it), and
2. You grant the project maintainer a perpetual, worldwide, non-exclusive, royalty-free, irrevocable license to use, modify, distribute, and re-license your contribution under the Elastic License 2.0 as well as under any future open-source, source-available, or commercial license chosen by the project maintainer.
