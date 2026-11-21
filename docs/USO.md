# Instalação e primeiro uso

1. Baixe `Restopdv.PrintAgent-win-x64.zip` nos Assets da release e extraia em uma pasta fixa do seu Windows 10/11 de 64 bits.
2. Abra `Restopdv.PrintAgent.exe`. O .NET já está incluído; não precisa instalar Node.js nem informar a URL da API.
3. No RestôPDV, entre em Configurações → Impressoras → Conectar Print Agent e confira a autorização nativa do Windows.
4. Selecione uma impressora física instalada pelo driver do fabricante. Ative “Iniciar com o Windows” se desejar.
5. Faça uma impressão de teste explícita e confira o papel. O aceite do spooler não comprova a saída física.

O EXE avulso também funciona; a configuração padrão é opcional. Para atualizar, saia pelo ícone da bandeja, substitua os arquivos do programa e reabra. Não exclua `%LOCALAPPDATA%\Restopdv.PrintAgent`: ali ficam configurações e autorizações protegidas do usuário.

Esta versão candidata não é assinada digitalmente. Se a política do computador bloquear o programa, solicite orientação ao suporte; não desative as proteções do Windows. A homologação física da central em vários dispositivos continua pendente.

Não é um driver de impressora nem um serviço Windows. O usuário precisa estar conectado ao Windows e o agente em execução. Não abra o programa de dentro do ZIP nem em pasta temporária.

Para verificar o download: `Get-FileHash .\Restopdv.PrintAgent-win-x64.zip -Algorithm SHA256` e compare com `SHA256SUMS.txt` da mesma release.
