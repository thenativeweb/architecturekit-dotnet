LIBRARY := src/ArchitectureKit/ArchitectureKit.csproj
TESTING := src/ArchitectureKit.Testing/ArchitectureKit.Testing.csproj
ASPNETCORE := src/ArchitectureKit.AspNetCore/ArchitectureKit.AspNetCore.csproj
TESTS := src/ArchitectureKit.Tests/ArchitectureKit.Tests.csproj

# The packages are validated against their baseline as they are packed (see
# src/ValidateThePackages.props), so the QA packs them as well, and does so before the tests, so
# that a change that breaks an application fails early.
qa: restore analyze build test

restore:
	@dotnet restore $(LIBRARY)
	@dotnet restore $(TESTING)
	@dotnet restore $(ASPNETCORE)
	@dotnet restore $(TESTS)

analyze:
	@dotnet format $(LIBRARY) --no-restore --verify-no-changes
	@dotnet format $(TESTING) --no-restore --verify-no-changes
	@dotnet format $(ASPNETCORE) --no-restore --verify-no-changes
	@dotnet format $(TESTS) --no-restore --verify-no-changes

test:
	@dotnet test --project $(TESTS)

format: restore
	@dotnet format $(LIBRARY) --no-restore
	@dotnet format $(TESTING) --no-restore
	@dotnet format $(ASPNETCORE) --no-restore
	@dotnet format $(TESTS) --no-restore

clean:
	@dotnet clean $(LIBRARY)
	@dotnet clean $(TESTING)
	@dotnet clean $(ASPNETCORE)
	@dotnet clean $(TESTS)

build: clean
	$(eval VERSION_RAW=$(shell git tag --points-at HEAD))
	$(eval VERSION=$(shell echo $(VERSION_RAW) | sed 's/^v//'))

# The packages are validated against their newest release before this commit, the baseline (see
# src/ValidateThePackages.props), which is the newest tag that the commit contains, other than its
# own, since a release tags its commit before packing it. Every release is thus validated against the
# one before it, so by that chain it stays compatible with all of them back to 1.0.0, and a member
# added after 1.0.0 is guarded from the next release on, which a fixed baseline would not do.
	$(eval BASELINE=$(shell git tag --list 'v*' --merged HEAD --no-contains HEAD --sort=-v:refname | head -1 | sed 's/^v//'))

# A clone without the history or the tags, such as a shallow one, has no baseline, and the pack would
# fail later on an empty version with a message that does not say why, so it stops here instead.
	@if [ -z "$(BASELINE)" ]; then \
		echo "No release precedes this commit, so the packages have no baseline to be validated against. Pack them in a clone that has the history and the tags."; \
		exit 1; \
	fi

# A commit without a tag, such as that of a pull request, is packed as the baseline, since the
# validation refuses an assembly version below that of the baseline.
	$(eval VERSION=$(or $(VERSION),$(BASELINE)))

	@dotnet pack $(LIBRARY) -c Release -p:Company="the native web GmbH" -p:Version=${VERSION} -p:PackageValidationBaselineVersion=${BASELINE} -o ./build/
	@dotnet pack $(TESTING) -c Release -p:Company="the native web GmbH" -p:Version=${VERSION} -p:PackageValidationBaselineVersion=${BASELINE} -o ./build/
	@dotnet pack $(ASPNETCORE) -c Release -p:Company="the native web GmbH" -p:Version=${VERSION} -p:PackageValidationBaselineVersion=${BASELINE} -o ./build/

# The testing and the HTTP package use internals of the core, so they depend on exactly the
# version of the core they were packed with. Their projects write that with a target that hooks
# into internals of NuGet, which silently stops working once NuGet renames them, so the packages
# themselves are checked, before anything is published.
	@for package in ArchitectureKit.Testing ArchitectureKit.AspNetCore; do \
		dependencies=$$(unzip -p ./build/$$package.${VERSION}.nupkg $$package.nuspec | grep '<dependency id="ArchitectureKit"'); \
		if [ -z "$$dependencies" ] || echo "$$dependencies" | grep -qvF 'version="[${VERSION}]"'; then \
			echo "The package $$package does not depend on exactly version ${VERSION} of ArchitectureKit:"; \
			echo "$$dependencies"; \
			exit 1; \
		fi; \
	done

# The XML documentation is what an IDE shows of the packages, and nothing fails without it, so each
# package is checked to hold it next to every assembly, for whichever target frameworks it has.
	@for package in ArchitectureKit ArchitectureKit.Testing ArchitectureKit.AspNetCore; do \
		files=$$(unzip -Z1 ./build/$$package.${VERSION}.nupkg); \
		assemblies=$$(echo "$$files" | grep "^lib/.*/$$package\.dll$$"); \
		if [ -z "$$assemblies" ]; then \
			echo "The package $$package holds no assembly."; \
			exit 1; \
		fi; \
		for assembly in $$assemblies; do \
			documentation=$$(echo "$$assembly" | sed 's/\.dll$$/.xml/'); \
			if ! echo "$$files" | grep -qxF "$$documentation"; then \
				echo "The package $$package does not hold the XML documentation next to $$assembly."; \
				exit 1; \
			fi; \
		done; \
	done

.PHONY: analyze \
		build \
		clean \
		format \
		qa \
		restore \
		test
