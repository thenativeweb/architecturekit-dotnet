OS_NAME := $(shell uname)
ifeq ($(OS_NAME), Darwin)
OPEN := open
else
OPEN := xdg-open
endif

LIBRARY := src/Pulse/Pulse.csproj
LIBRARY_DOMAIN := src/Pulse.LibraryDomain/Pulse.LibraryDomain.csproj
TESTS := src/Pulse.Tests/Pulse.Tests.csproj

DOTNET_MAJOR := $(shell dotnet --version | cut -d. -f1)
TEST_FRAMEWORK := net$(DOTNET_MAJOR).0

qa: analyze test

analyze:
	@dotnet format $(LIBRARY) --verify-no-changes
	@dotnet format $(LIBRARY_DOMAIN) --verify-no-changes
	@dotnet format $(TESTS) --verify-no-changes

test:
	@dotnet test $(TESTS) --framework $(TEST_FRAMEWORK) --verbosity normal

format:
	@dotnet format $(LIBRARY)
	@dotnet format $(LIBRARY_DOMAIN)
	@dotnet format $(TESTS)

clean:
	@dotnet clean $(LIBRARY)
	@dotnet clean $(LIBRARY_DOMAIN)
	@dotnet clean $(TESTS)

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
		test
