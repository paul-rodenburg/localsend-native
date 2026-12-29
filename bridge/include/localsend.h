#ifndef LOCALSEND_H
#define LOCALSEND_H

#include <stdbool.h>

/// Receives every engine event as a JSON object, on a background thread.
/// The string is only valid during the call.
typedef void (*localsend_callback)(const char *event);

/// Starts the engine. Only the first call has an effect and returns true.
bool localsend_start(localsend_callback callback);

/// Queues a JSON command. Returns false when it cannot be parsed.
bool localsend_send(const char *command);

/// Answers a JSON question about translations or release notes, at any time.
/// Release the result with localsend_free. NULL when it cannot be parsed.
char *localsend_ask(const char *question);
void localsend_free(char *answer);

#endif
