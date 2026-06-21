OS_NAME := $(shell uname)
ifeq ($(OS_NAME), Darwin)
OPEN := open
else
OPEN := xdg-open
endif

LIBRARY := src/EventSourcingKit/EventSourcingKit.csproj
SOLUTION := src/EventSourcingKit.sln

DOTNET_MAJOR := $(shell dotnet --version | cut -d. -f1)
TEST_FRAMEWORK := net$(DOTNET_MAJOR).0

qa: analyze test

analyze:
	@dotnet format $(SOLUTION) --verify-no-changes

test:
	@dotnet test $(SOLUTION) --framework $(TEST_FRAMEWORK) --verbosity normal

format:
	@dotnet format $(SOLUTION)

clean:
	@dotnet clean $(SOLUTION)

build: clean
	$(eval VERSION_RAW=$(shell git tag --points-at HEAD))
	$(eval VERSION=$(shell echo $(VERSION_RAW) | sed 's/^v//'))
	$(eval VERSION=$(or $(VERSION), 0.0.0))

	@dotnet pack $(LIBRARY) -c Release -p:Company="the native web GmbH" -p:Version=${VERSION} -o ./build/

dev-documentation:
	@docker run -it -p 3000:3000 -v ./documentation:/docs squidfunk/mkdocs-material serve -a 0.0.0.0:3000

build-documentation:
ifeq ($(GITHUB_ACTIONS), true)
	python -m mkdocs build \
		--config-file ./documentation/mkdocs.yml
else
	@docker run -it \
		-v ./documentation:/docs \
		squidfunk/mkdocs-material \
		build
endif

build-docker:
	$(eval VERSION_RAW=$(shell git tag --points-at HEAD))
	$(eval VERSION=$(shell echo $(VERSION_RAW) | sed 's/^v//'))
	$(eval IMAGE_VERSION=$(or $(VERSION), latest))

	@docker build \
		-t thenativeweb/eventsourcingkit-documentation:latest \
		-t thenativeweb/eventsourcingkit-documentation:$(IMAGE_VERSION) \
		./documentation/

.PHONY: analyze \
		build \
		build-docker \
		build-documentation \
		clean \
		dev-documentation \
		format \
		qa \
		test
