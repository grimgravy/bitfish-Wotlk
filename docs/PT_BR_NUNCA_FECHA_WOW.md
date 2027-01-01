# Bitfish nunca fecha o WoW

Auditoria: nao existe Kill/CloseMainWindow/WM_CLOSE/TerminateProcess no Bitfish.
O fechamento silencioso vinha do hook de EndScene: ele presumia os bytes
originais e sobrescrevia 5 bytes. Com o d3d9.dll do Modern WoW Renderer na
pasta do cliente, o EndScene aponta para dentro do renderer e esses bytes
sao outros; sobrescrever corrompia o renderer e o jogo fechava sem erro.

Correcao: o hook le os bytes reais e so instala no padrao original exato,
guardando os bytes verdadeiros para restaurar. Se houver outro hook
(renderer/overlay), ele recusa, escreve o motivo no log e nao toca no WoW.
Dispose so restaura o que o proprio Bitfish instalou. InjectAndExecute tem
timeout de 5s em vez de esperar para sempre.

Para pescar com renderer presente: renomear d3d9.dll para d3d9.dll.bak na
pasta do cliente, ou nao iniciar o Bitfish. Os dois hooks nao coexistem.
