#ifndef PRELUDE_TAG_FILE_H
#define PRELUDE_TAG_FILE_H

#include <stdbool.h>
#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

#pragma clang assume_nonnull begin

/// A file opened with TagLib. Each one owns its own file handle, so it must not be shared across threads.
typedef struct PreludeTagFile PreludeTagFile;

/// Receives one string at a time. The value is null for a key that has no values.
typedef void (*PreludeStringSink)(void *_Nullable context, const char *key, const char *_Nullable value);

/// Opens the file at a path in the file system's representation, which is UTF-8 on Windows.
PreludeTagFile *_Nullable prelude_tag_file_open(const char *path);
void prelude_tag_file_close(PreludeTagFile *file);

/// Every property in the file, one call for each value, keyed by TagLib's property names.
void prelude_tag_file_properties(PreludeTagFile *file, void *_Nullable context, PreludeStringSink sink);

/// The keys that the last save could not write to this format.
void prelude_tag_file_unsupported_properties(PreludeTagFile *file, void *_Nullable context, PreludeStringSink sink);

bool prelude_tag_file_uses_separate_totals(PreludeTagFile *file);

/// The front cover, or the first picture if none is marked as the front cover.
/// The bytes stay valid until the next call on the file.
const void *_Nullable prelude_tag_file_front_cover(PreludeTagFile *file, size_t *length);

/// Sets the values of a property. No values removes it.
void prelude_tag_file_set_values(PreludeTagFile *file, const char *key,
                                 const char *_Nonnull const *_Nullable values, size_t count);

/// Replaces the front cover, or removes the picture that is shown as it when there are no bytes.
/// Other pictures are kept.
void prelude_tag_file_set_front_cover(PreludeTagFile *file, const void *_Nullable bytes, size_t length);

bool prelude_tag_file_save(PreludeTagFile *file);
bool prelude_tag_file_remove_all_tags(PreludeTagFile *file);

/// The file extensions TagLib reads, as keys.
void prelude_tag_supported_extensions(void *_Nullable context, PreludeStringSink sink);

#pragma clang assume_nonnull end

#ifdef __cplusplus
}
#endif

#endif
