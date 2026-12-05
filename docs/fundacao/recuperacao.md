# Backup e recuperação

Objetivos de referência em homologação: RPO de 24 h, RTO de 4 h, com dados de teste comparáveis ao perfil de carga. Metas finais e retenção produtiva estão na decisão D04. PostgreSQL, objetos MinIO, configuração, manifesto de releases e chaves/segredos necessários à reativação compõem restauração. Chaves têm cópia segregada dos dados.

## Cópia consistente

1. Antes da janela programada, suspender comandos mutáveis e drenar jobs e uploads já iniciados. Liberar leituras somente se não criam trilhas que prejudiquem o ponto de corte. Garantir que não há remoções de objetos durante a janela.
2. Registrar ponto UTC e versão. Fazer dump PostgreSQL no formato custom por ferramenta containerizada com papel dedicado. Gerar manifesto de IDs, tamanhos e hashes de objetos referenciados e copiar os objetos com versionamento. Copiar configuração sem credenciais em claro.
3. Verificar soma e completude confrontando banco, manifesto e objetos. Cifrar com chave segregada, transmitir a destino fora da VPS e preservar histórico contra alteração acidental. Guardar marcador da cópia completa só depois de êxito. Retomar comandos todos juntos e emitir alerta no caso de falha.
4. Baseline fictício: cópia diária, 7 diárias e 4 semanais. Política produtiva precisa acomodar dados pessoais, contratos, legal hold e RPO, sem replicar segredos em relatórios. Ajustar espaço e janela para o volume observado.

## Exercício de recuperação

1. Abrir ambiente Compose isolado de rede e volumes da produção. Restaurar PostgreSQL com papel de manutenção e MinIO pré-configurado. Manter proxy público fechado e jobs/notificações pausados.
2. Conferir esquema, hash e referências. Reaplicar expurgos/holds posteriores ao ponto restaurado conforme registro operacional e preservar trilha. Conciliar filas, replay idempotente e objetos órfãos. Revogar sessões e revalidar chaves, usuários e RLS.
3. Verificar volumes e eventos por amostra fictícia e por contagem, consistência de faturas/acertos e leitura de PDFs. Rodar matriz de isolamento com dois tenants e dois clientes no mesmo tenant. Medir RPO e RTO.
4. Documentar versão restaurada, causa, dados faltantes, evidência e validação independente. Somente após autorização de produção, ativar domínio, jobs e ingresso de tráfego. Conservar o ambiente anterior conforme política para investigação.

Rodar exercício antes de produção, após alteração de formato ou versão crítica e trimestralmente. Alertar cópia vencida há 26 h, manifesto inconsistente, restauração não testada no período ou disco acima de 80%. Arquivo corrompido, faltando ou com status inconsistente mantém restauração sem exposição até tratamento.
