# Receta del devcontainer de UICascaron: el entorno para compilar, probar e iterar en local, con o sin editor.
#
# Es la receta de compilación de la demo (Demo/contenedor/Dockerfile, la imagen de Demo/scripts/contenedor.sh) más una
# capa propia del devcontainer. Desde la línea FROM hasta «Lo propio del devcontainer», las instrucciones son copia
# exacta de esa receta (los comentarios pueden diferir): así la imagen trae las mismas versiones fijas que la de
# contenedor.sh, y Docker reutiliza las capas si la imagen de la demo ya está construida. La CI no usa esta imagen: corre
# el mismo comando de la compuerta con el SDK que pide Demo/global.json. La compuerta de los PR controla que la copia
# siga siendo exacta (Demo/scripts/ci-local.sh, paso 0): si cambia la receta de la demo, hay que copiarla acá.
#
# Lo que agrega el devcontainer:
#   - un usuario «dev» con el UID y el GID de quien lo abre, para que bin/ y obj/ del repo montado sigan siendo suyos;
#   - /nuget para el volumen de la caché NuGet, escribible por cualquier UID (VS Code puede cambiar el del usuario);
#   - ~/.android para el volumen de las claves de adb, así un teléfono autorizado no vuelve a pedir permiso.
#
# Es linux/amd64, como la receta de la demo (JAVA_HOME y el SDK de Android son de x86_64).
#
# No trae depurador de línea de comandos: la traza es logcat (adb viene con platform-tools) y la autoprueba de la app.

FROM mcr.microsoft.com/dotnet/sdk:10.0.400-noble@sha256:4beef5b8919dcaa2dc924233bd069257e883cc7a061e09088a97d152d6a48510

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update && apt-get install -y --no-install-recommends \
        openjdk-17-jdk-headless \
        unzip zip curl git ca-certificates \
        libicu-dev locales \
        python3 openssl \
    && rm -rf /var/lib/apt/lists/*

# Los mensajes de dotnet salen en español, como en las corridas que cita la guía.
RUN sed -i 's/^# es_AR.UTF-8/es_AR.UTF-8/; s/^# en_US.UTF-8/en_US.UTF-8/' /etc/locale.gen && locale-gen

ENV JAVA_HOME=/usr/lib/jvm/java-17-openjdk-amd64 \
    ANDROID_HOME=/opt/android-sdk \
    ANDROID_SDK_ROOT=/opt/android-sdk

# SDK de Android: herramientas de línea de comandos fijadas por número de build.
RUN mkdir -p ${ANDROID_HOME}/cmdline-tools \
    && curl -fsSL -o /tmp/cmdline.zip \
        https://dl.google.com/android/repository/commandlinetools-linux-13114758_latest.zip \
    && unzip -q /tmp/cmdline.zip -d ${ANDROID_HOME}/cmdline-tools \
    && mv ${ANDROID_HOME}/cmdline-tools/cmdline-tools ${ANDROID_HOME}/cmdline-tools/latest \
    && rm /tmp/cmdline.zip

ENV PATH=${ANDROID_HOME}/cmdline-tools/latest/bin:${ANDROID_HOME}/platform-tools:${PATH}

RUN yes | sdkmanager --licenses > /dev/null \
    && sdkmanager --install \
        "platform-tools" \
        "platforms;android-36" \
        "platforms;android-35" \
        "build-tools;36.0.0" \
        "build-tools;35.0.0" \
    && rm -rf ${ANDROID_HOME}/.temp \
    && chmod -R a+rX ${ANDROID_HOME}

# El workload set fijo, 10.0.400.1 (MAUI 10.0.20). No va en Demo/global.json: con workloadVersion la compuerta fallaba
# en el runner (Demo/README.md, A5).
RUN dotnet workload install maui-android --version 10.0.400.1 --skip-sign-check \
    && dotnet nuget locals all --clear

# contenedor.sh corre como el usuario de quien llama (-u uid:gid), con HOME en /tmp/home.
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    LANG=es_AR.UTF-8
WORKDIR /work

# --- Lo propio del devcontainer ---------------------------------------------------------------------------------------
# La imagen base trae el usuario «ubuntu» con UID y GID 1000: si el UID o el GID pedidos ya existen, se renombran a «dev»;
# si no, se crean. dev.sh pasa los de quien lo llama; devcontainer.json pasa 1000 y VS Code los ajusta al abrir.
ARG USERNAME=dev
ARG USER_UID=1000
ARG USER_GID=1000
RUN if getent group "${USER_GID}" >/dev/null; then \
        groupmod -n "${USERNAME}" "$(getent group "${USER_GID}" | cut -d: -f1)"; \
    else groupadd -g "${USER_GID}" "${USERNAME}"; fi \
    && if getent passwd "${USER_UID}" >/dev/null; then \
        usermod -l "${USERNAME}" -d "/home/${USERNAME}" -m -g "${USER_GID}" -s /bin/bash "$(getent passwd "${USER_UID}" | cut -d: -f1)"; \
    else useradd -l -u "${USER_UID}" -g "${USER_GID}" -m -s /bin/bash "${USERNAME}"; fi \
    && mkdir -p /nuget "/home/${USERNAME}/.android" \
    && chmod 1777 /nuget \
    && chown "${USER_UID}:${USER_GID}" "/home/${USERNAME}/.android"

ENV NUGET_PACKAGES=/nuget/packages
USER ${USERNAME}
WORKDIR /workspaces
