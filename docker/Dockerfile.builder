FROM ghcr.io/openbios/fcode-utils:v1.2.1

# The first list builds all targets, the second one runs "make check"
RUN apt-get update && \
    apt-get install -y --no-install-recommends \
        make zip xz-utils gcc libc6-dev libc6-dev-i386 \
        gcc-aarch64-linux-gnu gcc-arm-linux-gnueabi \
        gcc-multilib-powerpc-linux-gnu gcc-powerpc64-linux-gnu \
        gcc-riscv64-linux-gnu gcc-multilib-sparc64-linux-gnu && \
    apt-get install -y --no-install-recommends \
        python3 qemu-system-arm qemu-system-misc qemu-system-ppc \
        qemu-system-riscv qemu-system-sparc qemu-system-x86 && \
    rm -rf /var/lib/apt/lists/*
