using System;
using System.Text;
using Magic;

namespace Bitfish
{
    public class Lua
    {
        private readonly Hook hook;
        private readonly BlackMagic blackMagic;

        public Lua(Hook hook, BlackMagic blackMagic)
        {
            this.hook = hook;
            this.blackMagic = blackMagic;
        }

        internal void DoString(string command)
        {
            // Allocate memory
            uint doStringArgCodecave = blackMagic.AllocateMemory(Encoding.UTF8.GetBytes(command).Length + 1);

            // Write value:
            blackMagic.WriteBytes(doStringArgCodecave, Encoding.UTF8.GetBytes(command));

            // Write the asm stuff for Lua_DoString
            var asm = new[]
            {
                "mov eax, " + doStringArgCodecave,
                "push 0",
                "push eax",
                "push eax",
                $"call {(Offsets.LUA_DO_STRING)}",
                "add esp, 0xC",
                "retn"
            };

            // Inject
            hook.InjectAndExecute(asm, false, out bool success);

            if (!success)
                Console.WriteLine("Failed to DoLuaString");

            // Free memory allocated
            blackMagic.FreeMemory(doStringArgCodecave);
        }

        // v4 — este método NÃO existia no Lua.cs original, por isso a v3
        // não compilava. Implementação correta para 3.3.5a (build 12340):
        //   CGGameObject_C::OnRightClick = 0x00711140, __thiscall,
        //   sem argumentos, 'this' (endereço do objeto) em ECX.
        // Fonte: OwnedCore, tópico "[3.3.5] CGGameObject_C__OnRightClick":
        //   mov ecx, address_of_the_gameobject
        //   call 0x00711140
        // Dentro dela o WoW verifica CanUseNow(), fecha loot anterior,
        // pega o player ativo e chama CGGameObject_C::Use().
        // NÃO passar um 2º parâmetro (autoLoot): a função nativa não
        // recebe nenhum, o autoLoot vem das configurações do jogador.
        internal void OnRightClickObject(uint objectAddress)
        {
            if (objectAddress == 0)
            {
                Console.WriteLine("OnRightClickObject ignorado: endereço 0.");
                return;
            }

            const uint CG_GAMEOBJECT_ON_RIGHT_CLICK = 0x00711140;

            var asm = new[]
            {
                "mov ecx, " + objectAddress,
                $"call {CG_GAMEOBJECT_ON_RIGHT_CLICK}",
                "retn"
            };

            hook.InjectAndExecute(asm, false, out bool success);

            if (!success)
                Console.WriteLine("Failed OnRightClickObject");
        }

        internal string GetLocalizedText(string localVar)
        {
            if (hook.isHooked)
            {
                uint space = blackMagic.AllocateMemory(Encoding.UTF8.GetBytes(localVar).Length + 1);

                blackMagic.WriteBytes(space, Encoding.UTF8.GetBytes(localVar));

                // Null check INSIDE the injected code: between our
                // C# check and the next EndScene frame, a logout can
                // destroy the player object; GetLocalizedText with
                // ecx=0 is the #132 crash at 007225E7 (null this).
                var asm = new[]
                {
                    "call " + Offsets.ACTIVE_PLAYER_OBJ,
                    "test eax, eax",
                    "je @empty",
                    "mov ecx, eax",
                    "push -1",
                    "mov edx, " + space + "",
                    "push edx",
                    "call " + ((uint) Offsets.GET_LOC_TEXT) ,
                    "retn",
                    "@empty:",
                    "mov eax, " + space + "",
                    "mov byte [eax], 0",
                    "retn",
                };

                string result = Encoding.UTF8.GetString(hook.InjectAndExecute(asm, true, out bool success));

                if (!success)
                    Console.WriteLine("Lua Localized text failed");

                // Free memory allocated
                blackMagic.FreeMemory(space);
                return result;
            }
            return "";
        }
    }
}
