// Net/NetProtocol.cs
// Versão do protocolo de rede (2026-12-06). Sobe a cada mudança que um cliente de outro build não entenderia do
// mesmo jeito (ex.: UnitPlanWire.hostAi da IA nova: um build antigo ignora o campo, replaneja a fera e dessincroniza).
// Vai no lobby (dado público "proto") e no aperto de mão da sala (RoomManager.ReportProtocolServerRpc).

namespace PangeaSkirmish
{
    public static class NetProtocol
    {
        /// <summary>
        /// Versão atual. Histórico: 1 = antes da IA nova (sem campo); 2 = IA do host (hostAi/reactionMode no plano,
        /// rascunhos da Visão arcana, envelope em pedaços, UnitStateEntry com postura); 3 = hash e snapshot do terreno
        /// destrutível; 4 = a floresta ganhou objetos: a mesma semente só dá o mesmo mapa entre versões iguais;
        /// 5 = vida e elemento dos objetos mudaram, o fogo deles entra no hash e no snapshot, o mapa sai das plantas (BattlePlan) e muda a cada camada da descida, com nova escolha de lugar;
        /// 6 = a rota da andada (WalkRoute), a ordem das casas (cada corpo no próprio ritmo), a troca de alvo da IA e a vida dos objetos mudaram;
        /// 7 = escudos, Esquiva perfeita, Visão arcana e Encharcado duram rounds, não ações;
        /// 8 = a IA confere o Dash na hora de usar e contorna quem parou no caminho dela; magia depois de uma que falhou por falta de recurso paga o custo;
        /// 9 = magias miram e ferem objetos;
        /// 10 = Terra nova: a Muralha tem formato, uso e dono no plano, no hash e no snapshot; paredes sofrem com Ar e choque térmico; Alcance dá +2 células;
        /// 11 = Ar novo: Rajada com batida, Furacão, Puxar e Vento forte; Passo do vento cai no alto das coisas, com Pressa e Onda; terreno alto muda alcance e dano nos dois sentidos; Dash e Compartilhar olham o lado de verdade no todos contra todos;
        /// o estado do anfitrião vai completo (escudos, efeitos, zonas, fila que atravessou o round, equipamento), só com ele planejando ou com o round resolvido, e o cliente pode pedir.
        /// 12 = fera com ação que veio do round anterior planeja o que sobra do round, e a fila nova entra depois dela em toda máquina;
        /// 13 = o mapa da descida segue e cresce em blocos, o grupo explora em tempo real depois da camada vencida, há relógio de dia e noite, e o estado
        /// do anfitrião leva a lista de objetos do mapa e onde cada corpo vai parar; o Rastro de fogo da Explosão fica no centro dela.
        /// 14 = o anfitrião avisa quem caiu (a votação de descida e o relógio do descanso não esperam por ele) e manda a votação aberta no estado.
        /// 15 = a partida não trava na montagem do time: quem cai antes de posicionar é esperado por 1 minuto e volta com nome, time e personagem, quem entra sem personagem só assiste, e o clique recusado avisa quem clicou;
        /// o Teleguiado de uma carga refaz a magia que errou, a partir de onde ela caiu, e sem clique ela volta no alvo; magia mirada no chão também contorna e gasta a carga; e, na exploração, o aperto de mão, a magia com incrementos e as recompensas direto no baú; e a planta do node seguinte encaixada ao lado do mapa.
        /// </summary>
        public const int Version = 15;

        /// <summary>Chave pública do lobby com a versão do host.</summary>
        public const string LobbyKey = "proto";

        /// <summary>Segundos que o host espera o cliente informar a versão antes de recusar (build antigo não informa).</summary>
        public const float HandshakeSeconds = 10f;

        /// <summary>Lê a versão publicada no lobby (ausente = 1, build antigo).</summary>
        public static int ParseLobby(string value) => int.TryParse(value, out int v) ? v : 1;

        /// <summary>Mensagem pt-BR para o jogador recusado.</summary>
        public static string MismatchMessage(int hostVersion, int myVersion) =>
            hostVersion > myVersion
                ? $"Versão do jogo diferente da sala (sala v{hostVersion}, sua v{myVersion}). Atualize o jogo para entrar."
                : $"Versão do jogo diferente da sala (sala v{hostVersion}, sua v{myVersion}). O anfitrião precisa atualizar o jogo.";
    }
}
