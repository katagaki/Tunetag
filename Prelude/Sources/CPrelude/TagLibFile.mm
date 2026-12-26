#import "TagLibFile.h"
#import "PreludeTagFile.h"

static void CollectValues(void *context, const char *key, const char *value) {
    NSMutableDictionary<NSString *, NSMutableArray<NSString *> *> *result = (__bridge NSMutableDictionary *)context;
    NSString *keyString = [NSString stringWithUTF8String:key] ?: @"";
    NSMutableArray<NSString *> *values = result[keyString];
    if (values == nil) {
        values = [NSMutableArray array];
        result[keyString] = values;
    }
    if (value != NULL) {
        [values addObject:[NSString stringWithUTF8String:value] ?: @""];
    }
}

static void CollectKeys(void *context, const char *key, const char *value) {
    NSMutableArray<NSString *> *result = (__bridge NSMutableArray *)context;
    [result addObject:[NSString stringWithUTF8String:key] ?: @""];
}

@implementation TagLibFile {
    PreludeTagFile *_file;
}

- (nullable instancetype)initWithPath:(NSString *)path {
    self = [super init];
    if (self == nil) {
        return nil;
    }
    _file = prelude_tag_file_open(path.fileSystemRepresentation);
    if (_file == NULL) {
        return nil;
    }
    return self;
}

- (void)dealloc {
    if (_file != NULL) {
        prelude_tag_file_close(_file);
    }
}

- (NSDictionary<NSString *, NSArray<NSString *> *> *)properties {
    NSMutableDictionary *result = [NSMutableDictionary dictionary];
    prelude_tag_file_properties(_file, (__bridge void *)result, CollectValues);
    return result;
}

- (NSArray<NSString *> *)unsupportedProperties {
    NSMutableArray *result = [NSMutableArray array];
    prelude_tag_file_unsupported_properties(_file, (__bridge void *)result, CollectKeys);
    return result;
}

- (BOOL)usesSeparateTotals {
    return prelude_tag_file_uses_separate_totals(_file);
}

- (void)setValues:(nullable NSArray<NSString *> *)values forProperty:(NSString *)key {
    const char *keyString = key.uppercaseString.UTF8String;
    if (values.count == 0) {
        prelude_tag_file_set_values(_file, keyString, NULL, 0);
        return;
    }
    const char **strings = (const char **)calloc(values.count, sizeof(const char *));
    for (NSUInteger index = 0; index < values.count; index++) {
        strings[index] = values[index].UTF8String;
    }
    prelude_tag_file_set_values(_file, keyString, strings, values.count);
    free(strings);
}

- (nullable NSData *)frontCover {
    size_t length = 0;
    const void *bytes = prelude_tag_file_front_cover(_file, &length);
    if (bytes == NULL || length == 0) {
        return nil;
    }
    return [NSData dataWithBytes:bytes length:length];
}

- (void)setFrontCover:(nullable NSData *)data {
    prelude_tag_file_set_front_cover(_file, data.bytes, data.length);
}

- (BOOL)save {
    const BOOL saved = prelude_tag_file_save(_file);
    NSArray<NSString *> *unsupportedKeys = self.unsupportedProperties;
    if (unsupportedKeys.count > 0) {
        NSLog(@"TagLibFile: Properties not supported by this format: %@", unsupportedKeys);
    }
    return saved;
}

- (BOOL)removeAllTags {
    return prelude_tag_file_remove_all_tags(_file);
}

+ (NSArray<NSString *> *)supportedExtensions {
    NSMutableArray<NSString *> *extensions = [NSMutableArray array];
    prelude_tag_supported_extensions((__bridge void *)extensions, CollectKeys);
    NSMutableArray<NSString *> *lowercased = [NSMutableArray arrayWithCapacity:extensions.count];
    for (NSString *extension in extensions) {
        [lowercased addObject:extension.lowercaseString];
    }
    return lowercased;
}

@end
