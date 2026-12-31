// The name QuestShade signs up with at ReShade (src/RealShade.cs does the rest). ReShade wants a DLL for that, and a mod's own isn't one Windows knows.
// Built with: cl /nologo /O1 /GS- /LD reshade_addon.c /link /NOENTRY /NODEFAULTLIB /OUT:reshade_addon.dll
__declspec(dllexport) const char *NAME = "QuestShade";
__declspec(dllexport) const char *AUTHOR = "MonkeOnYT";
__declspec(dllexport) const char *DESCRIPTION = "Lets QuestShade's menu switch ReShade's effects, and puts them on its photos and videos.";
__declspec(dllexport) const char *WEBSITE = "https://github.com/MonkeOnYT-glitch/QuestShade";
