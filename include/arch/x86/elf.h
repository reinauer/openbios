#include "autoconf.h"

#define ARCH_ELF_DATA ELFDATA2LSB
#ifdef CONFIG_AMD64
#ifndef EM_X86_64
#define EM_X86_64 62
#endif
#define ARCH_ELF_CLASS ELFCLASS64
#define ARCH_ELF_MACHINE_OK(x) ((x)==EM_X86_64)
typedef Elf64_Ehdr Elf_ehdr;
typedef Elf64_Phdr Elf_phdr;
#else
#define ARCH_ELF_CLASS ELFCLASS32
#define ARCH_ELF_MACHINE_OK(x) ((x)==EM_386 || (x)==EM_486)
typedef Elf32_Ehdr Elf_ehdr;
typedef Elf32_Phdr Elf_phdr;
#endif
