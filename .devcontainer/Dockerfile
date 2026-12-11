# .devcontainer/Dockerfile
# Sandboxed image for running Claude Code / OpenCode autonomously: the .NET 10
# SDK plus Node.js (for the agents), the OpenCode CLI, herdr, and the outbound-firewall
# tooling used to lock down network egress.

ARG NODE_VERSION=24

# .NET 10 SDK (Ubuntu 24.04 "noble"). global.json pins 10.0.302 with
# rollForward=latestMinor, and the :10.0 tag always carries the latest GA
# 10.0.x SDK, so the pin resolves without an extra install step.
FROM mcr.microsoft.com/dotnet/sdk:10.0

ARG NODE_VERSION=24
# UID/GID 1001: the base image (Ubuntu 24.04) already occupies 1000 with its
# stock 'ubuntu' user and 1654 with the .NET 'app' user, so 1001 avoids both
# without deleting base accounts. Exact value is irrelevant on a Windows host.
ARG USERNAME=developer
ARG USER_UID=1001
ARG USER_GID=$USER_UID

# System packages
RUN apt-get update && export DEBIAN_FRONTEND=noninteractive \
 && apt-get install -y --no-install-recommends \
      # Core dev tools
      git \
      curl \
      sudo \
      ca-certificates \
      gnupg \
      unzip \
      # Archiving the host publish output like the GitHub Actions runners do (.github/workflows/build.yml)
      zip \
      # Linting shell scripts, also used by actionlint for the run steps of GitHub Actions workflows
      shellcheck \
      # Search tools (the agents use these heavily)
      ripgrep \
      fd-find \
      jq \
      tree \
      # Shell
      zsh \
      # Opt-in remote access (herdr --remote); see sshd_config and start-sshd.sh
      openssh-server \
      # Networking (for the outbound firewall)
      iptables \
      iproute2 \
      dnsutils \
      ipset \
 && rm -rf /var/lib/apt/lists/*

# ─── Node.js (for Claude Code and OpenCode) ───
RUN curl -fsSL https://deb.nodesource.com/setup_${NODE_VERSION}.x | bash - \
 && apt-get install -y nodejs \
 && rm -rf /var/lib/apt/lists/*

# ─── OpenCode (SST terminal AI agent) ───
RUN npm install -g @opencode/cli@latest

# ─── herdr (terminal multiplexer for running several coding agents side by side) ───
# Static binary from the latest GitHub release; each image rebuild picks up the newest version.
# The binary is root-owned, so `herdr update` can't replace it as the developer user — rebuild instead.
RUN ARCH=$(dpkg --print-architecture) \
 && case "$ARCH" in \
      amd64) HERDR_ARCH="x86_64" ;; \
      arm64) HERDR_ARCH="aarch64" ;; \
      *)     echo "Unsupported architecture: $ARCH" && exit 1 ;; \
    esac \
 && curl -fsSL "https://github.com/ogulcancelik/herdr/releases/latest/download/herdr-linux-${HERDR_ARCH}" \
      -o /usr/local/bin/herdr \
 && chmod +x /usr/local/bin/herdr

# ─── actionlint (linter for the GitHub Actions workflows in .github/workflows) ───
# Official download script; each image rebuild picks up the newest version, same as herdr above.
RUN curl -fsSL https://raw.githubusercontent.com/rhysd/actionlint/main/scripts/download-actionlint.bash | bash -s -- latest /usr/local/bin

# ─── Azure CLI (az login for the azure-devops MCP server; see .devcontainer/post-create.sh) ───
# Official install script — it manages its own apt repo/GPG key and dependencies, same pattern
# as the Node.js install above. Runs at build time, before the outbound firewall exists.
RUN curl -sL https://aka.ms/InstallAzureCLIDeb | bash
# Opt out of telemetry — same reasoning as DOTNET_NOLOGO below: the outbound firewall doesn't
# allowlist Application Insights, so leaving it on only adds latency to every `az` invocation.
ENV AZURE_CORE_COLLECT_TELEMETRY=0

# Opt out of .NET telemetry / first-run experience — the outbound firewall blocks
# those endpoints anyway, so leaving them on only adds startup latency and noise.
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

# ─── ilspycmd (decompiler, for reverse-engineering third-party NuGet packages) ───
ENV PATH="${PATH}:/usr/local/dotnet/tools"
RUN dotnet tool install --tool-path /usr/local/dotnet/tools ilspycmd \
 && chmod -R a+rX /usr/local/dotnet/tools

# ─── Create non-root user ───
# The extra sudoers entries beyond init-firewall.sh are required by the
# docker-outside-of-docker feature, whose postStart hook forwards the host
# Docker socket as the (non-root) remote user.
RUN groupadd --gid $USER_GID $USERNAME \
 && useradd -s /bin/zsh --uid $USER_UID --gid $USER_GID -m $USERNAME \
 && { \
      echo "$USERNAME ALL=(root) NOPASSWD: /bin/bash /workspace/.devcontainer/init-firewall.sh"; \
      echo "$USERNAME ALL=(root) NOPASSWD: /usr/bin/tee -a /tmp/vscr-docker-from-docker.log"; \
      echo "$USERNAME ALL=(root) NOPASSWD: /usr/bin/tee /tmp/vscr-docker-from-docker.pid"; \
      echo "$USERNAME ALL=(root) NOPASSWD: /usr/bin/rm -rf /var/run/docker.sock"; \
      echo "$USERNAME ALL=(root) NOPASSWD: /usr/bin/socat *"; \
      echo "$USERNAME ALL=(root) NOPASSWD: /usr/sbin/groupmod --gid [0-9]* docker"; \
    } > /etc/sudoers.d/developer-devcontainer \
 && chmod 0440 /etc/sudoers.d/developer-devcontainer \
 && visudo -cf /etc/sudoers.d/developer-devcontainer

# ─── Directories ───
RUN mkdir -p /home/$USERNAME/.claude \
 && mkdir -p /home/$USERNAME/.config/opencode \
 && mkdir -p /home/$USERNAME/.config/gh \
 && mkdir -p /home/$USERNAME/.local/share/opencode \
 && mkdir -p /home/$USERNAME/.local/state/opencode \
 && mkdir -p /home/$USERNAME/.azure \
 && mkdir -p /home/$USERNAME/.config/herdr/plugins \
 && mkdir -p /home/$USERNAME/.local/share/sshd \
 && mkdir -p /commandhistory \
 && touch /commandhistory/.zsh_history \
 && chown -R $USERNAME:$USERNAME /home/$USERNAME \
 && chown -R $USERNAME:$USERNAME /commandhistory

# ─── Shell history persistence ───
RUN echo 'export HISTFILE=/commandhistory/.zsh_history' >> /home/$USERNAME/.zshrc \
 && echo 'export HISTSIZE=10000' >> /home/$USERNAME/.zshrc \
 && echo 'export SAVEHIST=10000' >> /home/$USERNAME/.zshrc

# ─── Container env for SSH sessions (start-sshd.sh) ───
# sshd hands a login only a minimal env, not the containerEnv that `docker exec` shells get, so
# PATH and the GIT_CONFIG_* overrides would be missing over SSH. Import them from PID 1 at login
# time — read in memory, never written to a file. PATH is replaced; anything sshd already set
# (HOME, USER, SSH_*) is kept. /etc/zsh/zshenv runs before the user's ~/.zshenv.
RUN cat >> /etc/zsh/zshenv <<'ZSH'

if [[ -n $SSH_CONNECTION && -r /proc/1/environ ]]; then
  for kv in ${(0)"$(</proc/1/environ)"}; do
    [[ ${kv%%=*} == PATH || ! -v ${kv%%=*} ]] && export "$kv"
  done
  unset kv
fi
ZSH

# ─── Workspace ───
# Match the bind-mount target in devcontainer.json so `devcontainer exec` and
# interactive shells start in the populated workspace, not an empty dir.
WORKDIR /workspace

USER $USERNAME

# Verify toolchain
RUN dotnet --version && node --version && opencode --version && herdr --version && az version && ilspycmd --version && actionlint -version && shellcheck --version && zip --version

ENV SHELL=/bin/zsh
CMD ["zsh"]