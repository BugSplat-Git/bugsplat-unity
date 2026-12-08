// IL2CPP links iOS P/Invokes statically, so a libbugsplat.a from before breadcrumbs and replay would fail the
// link on these symbols. Weak definitions keep that link working: the library's own definitions replace them
// whenever it has them, and the capability check keeps both features off when it does not.
#include <stddef.h>
#include <stdint.h>

#define BUGSPLAT_ERR_UNSUPPORTED 9

__attribute__((weak)) void bugsplat_options_set_sdk(void* options, const char* name, const char* version) {}
__attribute__((weak)) void bugsplat_options_set_breadcrumbs(void* options, int enabled, uint32_t breadcrumb_slots, uint32_t log_slots) {}
__attribute__((weak)) int bugsplat_add_breadcrumb_ex(const char* category, int level, const char* message, const char* data_json) { return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_add_log_line(const char* category, int level, const char* message, const char* data_json) { return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_replay_begin(uint32_t slot_count, uint32_t slot_capacity, uint32_t interval_ms, uint32_t max_width, uint32_t max_height) { return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_replay_add_frame(const void* jpeg, size_t size, uint32_t width, uint32_t height, int64_t capture_time_us) { return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int64_t bugsplat_session_clock_us(void) { return 0; }
__attribute__((weak)) void bugsplat_replay_end(void) {}
__attribute__((weak)) int bugsplat_breadcrumbs_buffer(const void** data, size_t* size) { *data = NULL; *size = 0; return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_replay_buffer(const void** data, size_t* size) { *data = NULL; *size = 0; return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_breadcrumbs_snapshot(void* out, size_t capacity, size_t* size) { *size = 0; return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_replay_snapshot(void* out, size_t capacity, size_t* size) { *size = 0; return BUGSPLAT_ERR_UNSUPPORTED; }
__attribute__((weak)) int bugsplat_breadcrumbs_empty(const void* data, size_t size) { return 0; }
