## Summary

<!-- Describe what this pull request changes and why. -->

## Related Issues

<!-- Link related issues using `Closes #<number>` so they close automatically on merge. -->

## Type of Change

- [ ] Bug fix (non-breaking change fixing an issue)
- [ ] New feature / filter / converter (non-breaking change adding functionality)
- [ ] Performance improvement
- [ ] Documentation / benchmarks update
- [ ] CI / build / repository maintenance
- [ ] Breaking change

## Checklist

- [ ] `dotnet build PixelSimd.sln -c Release` succeeds with 0 warnings (`TreatWarningsAsErrors` enabled).
- [ ] All unit tests in `tests/PixelSimd.Tests` pass (including scalar vs SIMD parity and edge cases such as `0x0`, `1x1`, odd widths, and alpha preservation).
- [ ] Core invariants preserved: zero external dependencies, zero LOH allocations (`>= 85,000` bytes), and scalar fallback parity.
- [ ] Benchmarks show no unintended allocations or regressions (if performance-sensitive code changed).
- [ ] XML documentation comments (`///`), `docs/MATHEMATICS.md`, and `README.md` updated where applicable.
- [ ] PR title follows [Conventional Commits](https://www.conventionalcommits.org/) (used as the squash commit message).
