using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public class PlayerData {
    public string Name { get; set; } = "";
    public int Score { get; set; }
    public int Streak { get; set; }
    public bool IsOnFire => Streak >= 3;
    public long FastestTimeMs { get; set; } = long.MaxValue;
    public string FastestTrackName { get; set; } = "";
    public string FastestTrackUrl { get; set; } = "";
    public string FastestCoverUrl { get; set; } = "";
}

public class GameProposal {
    public string Mode { get; set; } = "";
    public string Value { get; set; } = "";
    public long Timestamp { get; set; }
}

public class GameRoom {
    public string RoomCode { get; set; } = "";
    public string HostConnectionId { get; set; } = "";
    public ConcurrentDictionary<string, PlayerData> Players { get; set; } = new();
    public ConcurrentDictionary<string, GameProposal> Proposals { get; set; } = new();
    public ConcurrentDictionary<string, string> Votes { get; set; } = new();
    public List<GameProposal> VoteOptions { get; set; } = new();
    public GameProposal? ActiveSettings { get; set; }
    public bool IsPlaying { get; set; }
    public bool IsVoting { get; set; }
    public long QuestionStartTime { get; set; }
    public long GameStartTime { get; set; }
    public int CurrentQuestionId { get; set; }
    public bool IsQuestionOpen { get; set; }
    public string CurrentCorrectAnswer { get; set; } = "";
    public string CurrentAudioUrl { get; set; } = "";
    public string CurrentCoverUrl { get; set; } = "";
    public HashSet<string> WrongGuessersThisRound { get; set; } = new();
    public HashSet<string> PlayedAnswers { get; } = new();

    // Odanın durumunu değiştiren her işlem bu kilidin altında sırayla çalışır.
    // Aynı anda gelen cevaplar (çift puan, soru atlama, yanlışlıkla kilitlenme) bu sayede yarışmaz.
    public SemaphoreSlim Lock { get; } = new(1, 1);
}

public class GameHub : Hub {
    private const int WinningScore = 20;
    private const long FastAnswerThresholdMs = 2500;
    private const int TracksPerPlayer = 10;
    private const int MaxNameLength = 20;
    private const int MaxCategoryLength = 50;

    private readonly ITunesService _iTunesService;
    private static readonly ConcurrentDictionary<string, GameRoom> _rooms = new();
    private static readonly ConcurrentDictionary<string, string> _userRooms = new();

    public GameHub(ITunesService iTunesService) { _iTunesService = iTunesService; }

    public async Task CreateRoom(string playerName) {
        if (_userRooms.ContainsKey(Context.ConnectionId)) return;
        string? name = CleanName(playerName);
        if (name == null) {
            await Clients.Caller.SendAsync("AnswerResult", false, "msg_enter_name");
            return;
        }

        var room = new GameRoom { HostConnectionId = Context.ConnectionId };
        room.Players[Context.ConnectionId] = new PlayerData { Name = name };
        // Aynı kod çıkarsa mevcut odanın üzerine yazmamak için boş bir kod bulunana kadar dene
        do { room.RoomCode = GenerateRoomCode(); } while (!_rooms.TryAdd(room.RoomCode, room));
        _userRooms[Context.ConnectionId] = room.RoomCode;

        await Groups.AddToGroupAsync(Context.ConnectionId, room.RoomCode);
        await Clients.Caller.SendAsync("RoomJoined", room.RoomCode, true, name);
        await BroadcastLeaderboard(room.RoomCode);
    }

    public async Task JoinRoom(string roomCode, string playerName) {
        if (_userRooms.ContainsKey(Context.ConnectionId)) return;
        string? name = CleanName(playerName);
        if (name == null) {
            await Clients.Caller.SendAsync("AnswerResult", false, "msg_enter_name_code");
            return;
        }

        roomCode = (roomCode ?? "").Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(roomCode, out var room)) {
            await Clients.Caller.SendAsync("AnswerResult", false, "err_room_not_found");
            return;
        }

        await room.Lock.WaitAsync();
        try {
            if (!IsRoomAlive(room) || room.IsPlaying) {
                await Clients.Caller.SendAsync("AnswerResult", false, "err_room_not_found");
                return;
            }

            name = MakeUniqueName(room, name);
            room.Players[Context.ConnectionId] = new PlayerData { Name = name };
            _userRooms[Context.ConnectionId] = roomCode;

            await Groups.AddToGroupAsync(Context.ConnectionId, roomCode);
            await Clients.Caller.SendAsync("RoomJoined", roomCode, false, name);
            await BroadcastLeaderboard(roomCode);
            await Clients.Group(roomCode).SendAsync("PlayerJoinedEvent", name);

            // Oylama sürerken katılan oyuncu da oy verebilsin; yoksa oylama hiç bitmez
            if (room.IsVoting) await Clients.Caller.SendAsync("StartVoting", room.VoteOptions);
        } finally {
            room.Lock.Release();
        }
    }

    private string GenerateRoomCode() {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return new string(Enumerable.Repeat(chars, 5).Select(s => s[Random.Shared.Next(s.Length)]).ToArray());
    }

    public async Task SuggestCategory(string mode, string value) {
        if (!TryGetRoom(out var room)) return;
        if (mode != "Artist" && mode != "Genre") return;
        value = (value ?? "").Trim();
        if (value.Length == 0 || value.Length > MaxCategoryLength) return;
        if (room.IsPlaying || room.IsVoting) return;

        // Ağ isteği kilit dışında yapılır; sonuç kilit altında odaya işlenir
        int trackCount = await _iTunesService.GetTrackCountAsync(mode, value);

        await room.Lock.WaitAsync();
        try {
            if (!IsRoomAlive(room) || room.IsPlaying || room.IsVoting) return;
            if (!room.Players.TryGetValue(Context.ConnectionId, out var player)) return;

            if (trackCount < 0) {
                await Clients.Caller.SendAsync("AnswerResult", false, "err_service_unavailable");
                return;
            }

            int requiredTracks = room.Players.Count * TracksPerPlayer;
            if (trackCount < requiredTracks) {
                await Clients.Caller.SendAsync("ErrorNotEnoughTracks", value, trackCount, requiredTracks);
                return;
            }

            room.Proposals[Context.ConnectionId] = new GameProposal { Mode = mode, Value = value, Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };

            await Clients.Group(room.RoomCode).SendAsync("CategorySuggestedEvent", player.Name);
            await Clients.Group(room.RoomCode).SendAsync("ProposalCountUpdated", room.Proposals.Count, room.Players.Count);
        } finally {
            room.Lock.Release();
        }
    }

    public async Task StartGameByHost() {
        if (!TryGetRoom(out var room)) return;

        await room.Lock.WaitAsync();
        try {
            if (!IsRoomAlive(room)) return;
            if (room.HostConnectionId != Context.ConnectionId || room.IsPlaying || room.IsVoting) return;

            if (room.Proposals.IsEmpty) {
                await Clients.Caller.SendAsync("AnswerResult", false, "err_suggest_first");
                return;
            }

            var voteOptions = room.Proposals.Values
                .OrderBy(p => p.Timestamp)
                .GroupBy(p => p.Value.ToLowerInvariant())
                .Select(g => g.First())
                .ToList();

            if (voteOptions.Count == 1) {
                room.ActiveSettings = voteOptions[0];
                await StartGameInternal(room);
            } else {
                room.IsVoting = true;
                room.VoteOptions = voteOptions;
                room.Votes.Clear();
                await Clients.Group(room.RoomCode).SendAsync("StartVoting", voteOptions);
            }
        } finally {
            room.Lock.Release();
        }
    }

    public async Task SubmitVote(string voteValue) {
        if (!TryGetRoom(out var room)) return;

        await room.Lock.WaitAsync();
        try {
            if (!IsRoomAlive(room) || !room.IsVoting || !room.Players.ContainsKey(Context.ConnectionId)) return;
            if (!room.VoteOptions.Any(o => o.Value.Equals(voteValue, StringComparison.OrdinalIgnoreCase))) return;

            room.Votes[Context.ConnectionId] = voteValue;
            await TryFinishVoting(room);
        } finally {
            room.Lock.Release();
        }
    }

    // Kilit altında çağrılmalı. Odadaki herkes oy verdiyse kazananı seçip oyunu başlatır.
    private async Task TryFinishVoting(GameRoom room) {
        if (!room.IsVoting || room.Players.IsEmpty) return;

        var votes = room.Votes.Where(v => room.Players.ContainsKey(v.Key)).Select(v => v.Value).ToList();
        if (votes.Count < room.Players.Count) return;

        // En çok oy alan kazanır; eşitlikte ilk önerilen kategori seçilir
        var winner = room.VoteOptions
            .OrderByDescending(o => votes.Count(v => v.Equals(o.Value, StringComparison.OrdinalIgnoreCase)))
            .ThenBy(o => o.Timestamp)
            .First();

        room.IsVoting = false;
        room.ActiveSettings = winner;
        await Clients.Group(room.RoomCode).SendAsync("VotingFinished", winner.Value);
        await Task.Delay(2000);
        await StartGameInternal(room);
    }

    private async Task StartGameInternal(GameRoom room) {
        room.IsPlaying = true;
        room.IsVoting = false;
        room.VoteOptions = new();
        room.Votes.Clear();
        room.GameStartTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach(var p in room.Players.Values) {
            p.Score = 0; p.Streak = 0; p.FastestTimeMs = long.MaxValue;
            p.FastestTrackName = ""; p.FastestTrackUrl = ""; p.FastestCoverUrl = "";
        }
        room.PlayedAnswers.Clear();
        await Clients.Group(room.RoomCode).SendAsync("GameStarting", room.ActiveSettings!.Mode, room.ActiveSettings.Value);
        await SendNextQuestion(room);
    }

    private async Task SendNextQuestion(GameRoom room) {
        room.IsQuestionOpen = false;
        room.WrongGuessersThisRound.Clear();
        var settings = room.ActiveSettings!;
        var question = await _iTunesService.GetQuestionAsync(settings.Mode, settings.Value, room.PlayedAnswers);

        if (question != null) {
            room.CurrentQuestionId++;
            room.CurrentCorrectAnswer = question.CorrectAnswer;
            room.CurrentAudioUrl = question.AudioUrl;
            room.CurrentCoverUrl = question.CoverUrl;
            room.IsQuestionOpen = true;
            room.QuestionStartTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // Doğru cevap istemciye gönderilmez
            await Clients.Group(room.RoomCode).SendAsync("NewQuestionReceived", new {
                questionId = room.CurrentQuestionId,
                audioUrl = question.AudioUrl,
                options = question.Options,
                coverUrl = question.CoverUrl
            });
        } else {
            await Clients.Group(room.RoomCode).SendAsync("OutOfSongsEvent");
            await Task.Delay(3000);
            await ResetLobby(room);
        }
    }

    public async Task SubmitAnswer(int questionId, string answer) {
        if (!TryGetRoom(out var room)) return;

        await room.Lock.WaitAsync();
        try {
            if (!IsRoomAlive(room) || !room.IsPlaying || !room.IsQuestionOpen) return;
            // Önceki soruya ait geç gelen tıklamalar yeni soruda sayılmaz
            if (questionId != room.CurrentQuestionId) return;
            if (room.WrongGuessersThisRound.Contains(Context.ConnectionId)) return;
            if (!room.Players.TryGetValue(Context.ConnectionId, out var player)) return;

            string roomCode = room.RoomCode;
            long timeTakenMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - room.QuestionStartTime;
            bool isFast = timeTakenMs <= FastAnswerThresholdMs;

            if (answer == room.CurrentCorrectAnswer) {
                // Soru kapanır: bu cevaptan sonra gelenler puan alamaz
                room.IsQuestionOpen = false;
                int points = isFast ? 2 : 1;

                if(timeTakenMs < player.FastestTimeMs) {
                    player.FastestTimeMs = timeTakenMs;
                    player.FastestTrackName = room.CurrentCorrectAnswer;
                    player.FastestTrackUrl = room.CurrentAudioUrl;
                    player.FastestCoverUrl = room.CurrentCoverUrl;
                }

                if (player.Streak < 0) player.Streak = 0;
                player.Streak++;
                if (player.IsOnFire) points = isFast ? 3 : 2;

                foreach(var other in room.Players.Values) {
                    if(other != player && other.Streak > 0) {
                        other.Streak = 0;
                    }
                }

                player.Score += points;

                await Clients.Group(roomCode).SendAsync("PlayerGuessedEvent", player.Name, isFast, points);
                await BroadcastLeaderboard(roomCode, player.Name, true);

                if (player.Score >= WinningScore) {
                    double totalSeconds = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - room.GameStartTime) / 1000.0;
                    string timeString = string.Format("{0:0}:{1:00}", Math.Floor(totalSeconds / 60), Math.Floor(totalSeconds % 60));

                    await Clients.Group(roomCode).SendAsync("GameFinished", player.Name, timeString, player.FastestTrackName, player.FastestTrackUrl, player.FastestTimeMs, player.FastestCoverUrl);
                    await ResetLobby(room);
                } else {
                    await SendNextQuestion(room);
                }
            } else {
                room.WrongGuessersThisRound.Add(Context.ConnectionId);
                if (player.Streak > 0) player.Streak = 0;
                player.Streak--;

                if (player.Streak <= -2) {
                    player.Score--; player.Streak = 0;
                }

                await Clients.Caller.SendAsync("AnswerResult", false, "err_wrong_answer");
                await Clients.OthersInGroup(roomCode).SendAsync("PlayerGuessedWrongEvent", player.Name);
                await BroadcastLeaderboard(roomCode, player.Name, false);

                if (room.WrongGuessersThisRound.Count >= room.Players.Count) {

                    await Task.Delay(1500);

                    room.WrongGuessersThisRound.Clear();

                    await Clients.Group(roomCode).SendAsync("AllGuessedWrong");
                }
            }
        } finally {
            room.Lock.Release();
        }
    }

    private async Task BroadcastLeaderboard(string roomCode, string actionPlayerName = "", bool? isCorrect = null) {
        if (_rooms.TryGetValue(roomCode, out var room)) {
            var sortedList = room.Players.Values.OrderByDescending(p => p.Score).ToList();
            await Clients.Group(roomCode).SendAsync("LeaderboardUpdated", sortedList, actionPlayerName, isCorrect);
        }
    }

    private async Task ResetLobby(GameRoom room) {
        room.IsPlaying = false;
        room.IsVoting = false;
        room.IsQuestionOpen = false;
        room.VoteOptions = new();
        room.Proposals.Clear();
        room.Votes.Clear();
        foreach(var p in room.Players.Values) { p.Score = 0; p.Streak = 0; }
        await Clients.Group(room.RoomCode).SendAsync("ResetToLobby");
        await BroadcastLeaderboard(room.RoomCode);
    }

    public override async Task OnDisconnectedAsync(Exception? exception) {
        if (_userRooms.TryRemove(Context.ConnectionId, out var roomCode) && _rooms.TryGetValue(roomCode, out var room)) {
            await room.Lock.WaitAsync();
            try {
                room.Players.TryRemove(Context.ConnectionId, out _);
                room.Votes.TryRemove(Context.ConnectionId, out _);
                room.WrongGuessersThisRound.Remove(Context.ConnectionId);

                if (room.Players.IsEmpty) {
                    _rooms.TryRemove(roomCode, out _);
                } else {
                    if (room.HostConnectionId == Context.ConnectionId) {
                        room.HostConnectionId = room.Players.Keys.First();
                        await Clients.Client(room.HostConnectionId).SendAsync("YouAreNowHost");
                    }

                    await BroadcastLeaderboard(roomCode);

                    if (room.IsVoting) {
                        // Ayrılan oyuncu oy vermemişse kalanların oyları yeterli olabilir
                        await TryFinishVoting(room);
                    } else if (room.IsPlaying && room.IsQuestionOpen && room.WrongGuessersThisRound.Count >= room.Players.Count) {
                        room.WrongGuessersThisRound.Clear();
                        await Clients.Group(roomCode).SendAsync("AllGuessedWrong");
                    }
                }
            } finally {
                room.Lock.Release();
            }
        }
        await base.OnDisconnectedAsync(exception);
    }

    private bool TryGetRoom([NotNullWhen(true)] out GameRoom? room) {
        room = null;
        return _userRooms.TryGetValue(Context.ConnectionId, out var roomCode) && _rooms.TryGetValue(roomCode, out room);
    }

    // Kilidi beklerken oda boşalıp silinmiş olabilir
    private static bool IsRoomAlive(GameRoom room) =>
        _rooms.TryGetValue(room.RoomCode, out var current) && ReferenceEquals(current, room);

    private static string? CleanName(string? name) {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        return name.Length > MaxNameLength ? name[..MaxNameLength] : name;
    }

    // Skor tablosu ve olaylar oyuncuyu isimle eşleştirdiği için oda içinde isimler benzersiz olmalı
    private static string MakeUniqueName(GameRoom room, string name) {
        string candidate = name;
        int suffix = 2;
        while (room.Players.Values.Any(p => p.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase))) {
            candidate = $"{name} ({suffix++})";
        }
        return candidate;
    }
}
