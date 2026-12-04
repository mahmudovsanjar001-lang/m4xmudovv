# Cross-platform Makefile for m4xmudovv.
# Works with POSIX make on Linux, macOS and Windows (Git Bash / WSL).
# Run `make` or `make help` to list the available targets.

SHELL := /bin/sh
DOTNET ?= dotnet
PYTHON ?= python3
PROJECT := src/m4xmudovv/m4xmudovv.csproj
PUBLISH_DIR := publish

.DEFAULT_GOAL := help
.PHONY: help test build publish installer clean

help: ## Show this help
	@echo "m4xmudovv build targets:"
	@echo ""
	@awk 'BEGIN {FS = ":.*## "} /^[a-zA-Z_-]+:.*## / {printf "  make %-12s %s\n", $$1, $$2}' $(MAKEFILE_LIST)
	@echo ""
	@echo "Typical flow: make test && make build"
	@echo "Windows installer: make installer (Inno Setup required; see build-installer.sh)"

test: ## Run the Python regression tests
	$(PYTHON) tests/widgets_review_tests.py

build: ## Build the app in Release mode
	$(DOTNET) build $(PROJECT) -c Release

publish: ## Publish the self-contained Windows x64 app to publish/
	$(DOTNET) publish $(PROJECT) -c Release -r win-x64 --self-contained true \
		-p:PublishReadyToRun=true -p:DebugType=None -p:DebugSymbols=false \
		-o $(PUBLISH_DIR)

installer: ## Publish and build the Windows installer (build-installer.sh)
	./build-installer.sh

clean: ## Clean build outputs, publish/ and dist/
	-$(DOTNET) clean $(PROJECT) -c Release
	rm -rf $(PUBLISH_DIR) dist
