#include <dlfcn.h>

// ABI used by the Android MojoSDL video backend. LTW exposes GL and links Android EGL.
struct {
    int force_gles_context, override_major_version, disp_width, disp_height;
    float disp_hz;
} mojoexec_renderspec = {1, 3, 0, 0, 0};

void *mojoexec_acq_egl_handle(void) {
    return dlopen("libltw.so", RTLD_NOW | RTLD_LOCAL);
}

void *mojoexec_acq_vulkan_handle(void) {
    return dlopen("libvulkan.so", RTLD_NOW | RTLD_LOCAL);
}

// Starlight leaves CPU affinity to Android.
void mojoexec_make_bigcore_affine(void) {}
