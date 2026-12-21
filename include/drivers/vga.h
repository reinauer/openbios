#ifndef VIDEO_VGA_H
#define VIDEO_VGA_H

/* drivers/vga_vbe.c */
void vga_set_color(int i, unsigned int r, unsigned int g, unsigned int b);
void vga_vbe_set_mode(int width, int height, int depth);
void vga_vbe_init(const char *path, unsigned long fb, uint32_t fb_size,
                  unsigned long rom, uint32_t rom_size);

extern volatile uint32_t *dac;

#endif /* VIDEO_VGA_H */
