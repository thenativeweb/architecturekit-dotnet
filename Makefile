LIBRARY := src/ArchitectureKit/ArchitectureKit.csproj

qa: restore analyze

restore:
	@dotnet restore $(LIBRARY)

analyze:
	@dotnet format $(LIBRARY) --no-restore --verify-no-changes

format: restore
	@dotnet format $(LIBRARY) --no-restore

clean:
	@dotnet clean $(LIBRARY)

build: clean
	$(eval VERSION_RAW=$(shell git tag --points-at HEAD))
	$(eval VERSION=$(shell echo $(VERSION_RAW) | sed 's/^v//'))
	$(eval VERSION=$(or $(VERSION), 0.0.0))

	@dotnet pack $(LIBRARY) -c Release -p:Company="the native web GmbH" -p:Version=${VERSION} -o ./build/

.PHONY: analyze \
		build \
		clean \
		format \
		qa \
		restore
