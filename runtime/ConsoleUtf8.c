/* Initialize only this program's console code pages, before the exercise main. */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

static void __cdecl c_learn_console_utf8(void)
{
    SetConsoleOutputCP(CP_UTF8);
    SetConsoleCP(CP_UTF8);
}

#pragma section(".CRT$XCU", read)
__declspec(allocate(".CRT$XCU"))
void (__cdecl *c_learn_console_initializer)(void) = c_learn_console_utf8;
#ifdef _M_IX86
#pragma comment(linker, "/include:_c_learn_console_initializer")
#else
#pragma comment(linker, "/include:c_learn_console_initializer")
#endif
